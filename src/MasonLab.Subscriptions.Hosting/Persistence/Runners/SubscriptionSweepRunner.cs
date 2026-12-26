using MasonLab.Subscriptions.Application.Invoices.Services;
using MasonLab.Subscriptions.Application.Lifecycle.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using MasonLab.Subscriptions.Hosting.Application.Interfaces;
using MasonLab.Subscriptions.Hosting.Application.Models;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MasonLab.Subscriptions.Hosting.Persistence.Runners;

/// <summary>The sweep on the EF Core tables, claiming with the subscription lease column.</summary>
/// <typeparam name="TContext">Your context, with the subscription model applied.</typeparam>
/// <param name="contexts">Your context factory.</param>
/// <param name="notifier">Sends reminders.</param>
/// <param name="options">Hosting options.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The log.</param>
public sealed partial class SubscriptionSweepRunner<TContext>(
    IDbContextFactory<TContext> contexts,
    ISubscriptionNotifier notifier,
    IOptions<SubscriptionHostingOptions> options,
    TimeProvider time,
    ILogger<SubscriptionSweepRunner<TContext>> logger) : ISubscriptionSweepRunner
    where TContext : DbContext
{
    private readonly SubscriptionHostingOptions _options = options.Value;

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> ClaimDueAsync(CancellationToken cancellationToken = default)
    {
        var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var claimed = await context.ClaimDueAsync(time.GetUtcNow().UtcDateTime, _options.SweepLease, _options.BatchSize, cancellationToken).ConfigureAwait(false);
            return [.. claimed.Select(s => s.Id)];
        }
    }

    /// <inheritdoc />
    public async Task<SweepStep> SweepAsync(Guid subscriptionId, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var subscription = await context.Set<Subscription>()
                .IgnoreQueryFilters([SubscriptionModelBuilderExtensions.SubscriberFilterName])
                .SingleOrDefaultAsync(s => s.Id == subscriptionId, cancellationToken)
                .ConfigureAwait(false);
            if (subscription is null)
            {
                return SweepStep.Nothing;
            }

            var plan = await context.Set<Plan>().SingleAsync(p => p.Id == subscription.PlanId, cancellationToken).ConfigureAwait(false);
            var openDueAt = await OpenDueAtAsync(context, subscription, cancellationToken).ConfigureAwait(false);
            var action = SubscriptionSchedule.DueAction(subscription, openDueAt, _options.Dials, now);
            SubscriptionError? refused = null;
            var nextReview = (DateTime?)null;
            switch (action)
            {
                case null:
                    break;
                case { } reminder when SubscriptionSchedule.IsReminder(reminder):
                    await notifier.NotifyAsync(subscription, reminder, cancellationToken).ConfigureAwait(false);
                    break;
                case SubscriptionAction.Renewal when subscription.Provider == PaymentProviders.Manual:
                    refused = await RenewByHandAsync(context, subscription, plan, now, cancellationToken).ConfigureAwait(false);
                    openDueAt = await OpenDueAtAsync(context, subscription, cancellationToken).ConfigureAwait(false);
                    break;
                case SubscriptionAction.Renewal:
                    // The provider renews it; its order arrives by webhook. Look again later, not on every run.
                    nextReview = now + _options.ProviderRenewalRecheck;
                    break;
                default:
                    refused = SubscriptionSweep.Apply(subscription, plan, action.Value, now);
                    break;
            }

            if (refused is not null)
            {
                LogRefused(subscription.Id, action, refused.Message);
            }

            subscription.ScheduleReview(nextReview ?? SubscriptionSchedule.NextReviewAt(subscription, openDueAt, _options.Dials, justSent: action));
            context.ReleaseClaim(subscription);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return new SweepStep(action, refused);
        }
    }

    /// <inheritdoc />
    public async Task<SweepReport> RunAsync(CancellationToken cancellationToken = default)
    {
        int claimed = 0, acted = 0, refused = 0, failed = 0;
        while (true)
        {
            var batch = await ClaimDueAsync(cancellationToken).ConfigureAwait(false);
            if (batch.Count == 0)
            {
                return new SweepReport(claimed, acted, refused, failed);
            }

            claimed += batch.Count;
            foreach (var id in batch)
            {
                try
                {
                    var step = await SweepAsync(id, cancellationToken).ConfigureAwait(false);
                    acted += step.Action is null ? 0 : 1;
                    refused += step.Refused is null ? 0 : 1;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // Its claim lapses and a later run takes it again.
                    LogFailed(exception, id);
                    failed++;
                }
            }

            if (batch.Count < _options.BatchSize)
            {
                return new SweepReport(claimed, acted, refused, failed);
            }
        }
    }

    private async Task<SubscriptionError?> RenewByHandAsync(DbContext context, Subscription subscription, Plan plan, DateTime now, CancellationToken cancellationToken)
    {
        if ((subscription.PendingPriceId ?? subscription.PriceId) is not { } priceId)
        {
            return SubscriptionError.Conflict($"Subscription {subscription.Id} has no price to renew on.");
        }

        var price = await context.Set<Price>().SingleAsync(p => p.Id == priceId, cancellationToken).ConfigureAwait(false);
        var invoice = ManualBilling.Renew(subscription, plan, price, now, _options.ManualInvoiceDueDays);
        if (!invoice.IsSuccess)
        {
            return invoice.Error;
        }

        if (await context.AssignInvoiceNumberAsync(invoice.Value!, _options.InvoiceNumberPrefix, cancellationToken).ConfigureAwait(false) is { } unnumbered)
        {
            return unnumbered;
        }

        context.Add(invoice.Value!);
        if (invoice.Value!.Total == 0m)
        {
            return ManualBilling.SettleZeroTotal(subscription, invoice.Value, now);
        }

        return null;
    }

    private static async Task<DateTime?> OpenDueAtAsync(DbContext context, Subscription subscription, CancellationToken cancellationToken)
    {
        var tracked = context.ChangeTracker.Entries<Invoice>()
            .Where(e => e.State == EntityState.Added && e.Entity.SubscriptionId == subscription.Id && e.Entity.Status == InvoiceStatus.Open)
            .Select(e => (e.Entity.PeriodStart, e.Entity.DueAt));
        var stored = await context.Set<Invoice>()
            .IgnoreQueryFilters([SubscriptionModelBuilderExtensions.SubscriberFilterName])
            .Where(i => i.SubscriptionId == subscription.Id && i.Status == InvoiceStatus.Open)
            .Select(i => new { i.PeriodStart, i.DueAt })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return SubscriptionSchedule.OpenInvoiceDueAt(subscription, stored.Select(i => (i.PeriodStart, i.DueAt)).Concat(tracked));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sweep refused {Action} on subscription {SubscriptionId}: {Reason}")]
    private partial void LogRefused(Guid subscriptionId, SubscriptionAction? action, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Sweep failed on subscription {SubscriptionId}.")]
    private partial void LogFailed(Exception exception, Guid subscriptionId);
}
