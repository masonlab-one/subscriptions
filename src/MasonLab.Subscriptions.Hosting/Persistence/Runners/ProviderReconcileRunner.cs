using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.Application.Lifecycle.Services;
using MasonLab.Subscriptions.Application.Providers.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using MasonLab.Subscriptions.Hosting.Application.Interfaces;
using MasonLab.Subscriptions.Hosting.Application.Models;
using MasonLab.Subscriptions.Hosting.Persistence.Queries;
using MasonLab.Subscriptions.Hosting.Application.Services;
using MasonLab.Subscriptions.Infrastructure.Payments;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MasonLab.Subscriptions.Hosting.Persistence.Runners;

/// <summary>Reconciliation on the EF Core tables.</summary>
/// <typeparam name="TContext">Your context, with the subscription model applied.</typeparam>
/// <param name="contexts">Your context factory.</param>
/// <param name="providers">The registered providers.</param>
/// <param name="webhooks">Requeues stale deliveries.</param>
/// <param name="steps">Extra steps, run in order.</param>
/// <param name="health">Which providers are down.</param>
/// <param name="options">Hosting options.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The log.</param>
public sealed partial class ProviderReconcileRunner<TContext>(
    IDbContextFactory<TContext> contexts,
    PaymentProviderRegistry providers,
    WebhookProcessor webhooks,
    IEnumerable<IReconcileStep> steps,
    ProviderHealth health,
    IOptions<SubscriptionHostingOptions> options,
    TimeProvider time,
    ILogger<ProviderReconcileRunner<TContext>> logger) : IProviderReconcileRunner
    where TContext : DbContext
{
    private readonly SubscriptionHostingOptions _options = options.Value;

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> PageAsync(int skip, CancellationToken cancellationToken = default)
    {
        var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            ArgumentOutOfRangeException.ThrowIfNegative(skip);
            return await context.Set<Subscription>()
                .IgnoreQueryFilters([SubscriptionModelBuilderExtensions.SubscriberFilterName])
                .Where(s => s.Provider != PaymentProviders.Manual && s.ProviderSubscriptionId != null)
                .OrderBy(s => s.Id)
                .Select(s => s.Id)
                .Skip(skip)
                .Take(_options.BatchSize)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<ProviderSyncOutcome?> ReconcileAsync(Guid subscriptionId, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var subscription = await context.Set<Subscription>()
                .IgnoreQueryFilters([SubscriptionModelBuilderExtensions.SubscriberFilterName])
                .SingleOrDefaultAsync(s => s.Id == subscriptionId, cancellationToken)
                .ConfigureAwait(false);
            if (subscription?.ProviderSubscriptionId is not { } providerSubscriptionId || !health.IsAvailable(subscription.Provider, now))
            {
                return null;
            }

            var receiver = providers.Resolve<IPaymentEventReceiver>(subscription.Provider);
            if (!receiver.IsSuccess)
            {
                return null;
            }

            var read = await receiver.Value!.GetSubscriptionAsync(providerSubscriptionId, cancellationToken).ConfigureAwait(false);
            if (!read.IsSuccess)
            {
                health.Report(subscription.Provider, read.Error!, now);
                if (read.Error!.Code == SubscriptionErrorCodes.ProviderUnavailable)
                {
                    return null;
                }

                throw new InvalidOperationException($"{subscription.Provider} refused to read subscription {providerSubscriptionId}: {read.Error.Message}");
            }

            health.ReportAvailable(subscription.Provider);
            var state = read.Value!;
            if (!subscription.IsNewerProviderReport(state.ModifiedAt) && subscription.ProviderModifiedAt is not null)
            {
                return ProviderSyncOutcome.Unchanged;
            }

            if (await ProviderPriceLookup.CheckFirstReportAsync(context, subscription, subscription.Provider, state, cancellationToken)
                .ConfigureAwait(false) is { } unlinked)
            {
                LogUnlinked(subscription.Id, subscription.Provider, providerSubscriptionId, unlinked.Message);
                return ProviderSyncOutcome.Drift;
            }

            var followed = await ProviderPriceLookup.FollowAsync(context, subscription, state, ProviderSyncMode.Reconciliation, cancellationToken)
                .ConfigureAwait(false);
            var plan = await context.Set<Plan>().SingleAsync(p => p.Id == subscription.PlanId, cancellationToken).ConfigureAwait(false);
            var open = await context.Set<Invoice>()
                .IgnoreQueryFilters([SubscriptionModelBuilderExtensions.SubscriberFilterName])
                .Where(i => i.SubscriptionId == subscription.Id && i.Status == InvoiceStatus.Open)
                .Select(i => new { i.PeriodStart, i.DueAt })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var refusedPayment = open.Any(i => i.DueAt <= now);
            var outcome = ProviderStateSync.Apply(
                subscription, plan, state, ProviderSyncMode.Reconciliation, subscription.ProviderModifiedAt is null, refusedPayment, now);
            if (!outcome.IsSuccess)
            {
                throw new InvalidOperationException($"Subscription {subscription.Id} could not follow {subscription.Provider}: {outcome.Error!.Message}");
            }

            var result = ProviderPriceLookup.Combine(followed, outcome.Value);

            if (result != ProviderSyncOutcome.Drift)
            {
                // A drift is left unrecorded, so the next run (or the next event) looks at it again.
                subscription.RecordProviderReport(state.ModifiedAt);
            }

            var openDueAt = SubscriptionSchedule.OpenInvoiceDueAt(subscription, open.Select(i => (i.PeriodStart, i.DueAt)));
            subscription.ScheduleReview(SubscriptionSchedule.NextReviewAt(subscription, openDueAt, _options.Dials));
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            if (result == ProviderSyncOutcome.Drift)
            {
                LogDrift(subscription.Id, subscription.Provider, providerSubscriptionId);
            }

            return result;
        }
    }

    /// <inheritdoc />
    public async Task<ReconcileReport> RunAsync(CancellationToken cancellationToken = default)
    {
        var requeued = await webhooks.RequeueStaleAsync(cancellationToken).ConfigureAwait(false);
        var recovered = await RecoverFirstPaymentsAsync(cancellationToken).ConfigureAwait(false);
        int checkedCount = 0, changed = 0, drift = 0, skipped = 0, failed = 0;
        var skip = 0;
        while (true)
        {
            var page = await PageAsync(skip, cancellationToken).ConfigureAwait(false);
            foreach (var id in page)
            {
                try
                {
                    switch (await ReconcileAsync(id, cancellationToken).ConfigureAwait(false))
                    {
                        case null:
                            skipped++;
                            break;
                        case ProviderSyncOutcome.Changed:
                            checkedCount++;
                            changed++;
                            break;
                        case ProviderSyncOutcome.Drift:
                            checkedCount++;
                            drift++;
                            break;
                        default:
                            checkedCount++;
                            break;
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    LogFailed(exception, id);
                    failed++;
                }
            }

            if (page.Count < _options.BatchSize)
            {
                break;
            }

            skip += page.Count;
        }

        var now = time.GetUtcNow().UtcDateTime;
        foreach (var step in steps)
        {
            try
            {
                await step.RunAsync(now, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogStepFailed(exception, step.Name);
            }
        }

        return new ReconcileReport(requeued, checkedCount, changed, drift, skipped, failed, recovered);
    }

    // A checkout whose every webhook was lost leaves the subscription waiting for a first payment the provider has taken:
    // without the provider's id it cannot be read back. A provider that lists a subscriber's subscriptions finds it by
    // the id the checkout stamped. It is bound here, and the bound pass that follows applies it.
    private async Task<int> RecoverFirstPaymentsAsync(CancellationToken cancellationToken)
    {
        if (_options.RecoverFirstPaymentsWithin <= TimeSpan.Zero)
        {
            return 0;
        }

        var now = time.GetUtcNow().UtcDateTime;
        var since = now - _options.RecoverFirstPaymentsWithin;
        var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var waiting = await context.Set<Subscription>()
                .IgnoreQueryFilters([SubscriptionModelBuilderExtensions.SubscriberFilterName])
                .Where(s => s.Provider != PaymentProviders.Manual && s.ProviderSubscriptionId == null
                    && s.State == SubscriptionState.Incomplete && s.CreatedAt >= since)
                .OrderBy(s => s.Id)
                .Take(_options.BatchSize)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var recovered = 0;
            foreach (var subscription in waiting)
            {
                try
                {
                    if (await RecoverAsync(context, subscription, now, cancellationToken).ConfigureAwait(false))
                    {
                        recovered++;
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    LogFailed(exception, subscription.Id);
                    context.ChangeTracker.Clear();
                }
            }

            return recovered;
        }
    }

    private async Task<bool> RecoverAsync(DbContext context, Subscription subscription, DateTime now, CancellationToken cancellationToken)
    {
        if (!health.IsAvailable(subscription.Provider, now)
            || providers.Resolve<IPaymentCustomerSubscriptions>(subscription.Provider) is not { IsSuccess: true } lister)
        {
            return false;
        }

        var listed = await lister.Value!.ListCustomerSubscriptionsAsync(subscription.SubscriberId, cancellationToken).ConfigureAwait(false);
        if (!listed.IsSuccess)
        {
            health.Report(subscription.Provider, listed.Error!, now);
            return false;
        }

        health.ReportAvailable(subscription.Provider);
        if (listed.Value!.FirstOrDefault(s => s.LocalSubscriptionId == subscription.Id) is not { } state
            || subscription.BindProvider(subscription.Provider, state.CustomerId, state.SubscriptionId) is not null)
        {
            return false;
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        LogRecovered(subscription.Id, subscription.Provider, state.SubscriptionId);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Subscription {SubscriptionId} was waiting for a first payment that {Provider} took as subscription {ProviderSubscriptionId}; its webhooks never arrived. Bound now.")]
    private partial void LogRecovered(Guid subscriptionId, string provider, string providerSubscriptionId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Subscription {SubscriptionId} drifts from {Provider} subscription {ProviderSubscriptionId}; left for an operator.")]
    private partial void LogDrift(Guid subscriptionId, string provider, string providerSubscriptionId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Subscription {SubscriptionId} does not follow {Provider} subscription {ProviderSubscriptionId} yet: {Reason}")]
    private partial void LogUnlinked(Guid subscriptionId, string provider, string providerSubscriptionId, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Reconciling subscription {SubscriptionId} failed.")]
    private partial void LogFailed(Exception exception, Guid subscriptionId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Reconcile step {Step} failed.")]
    private partial void LogStepFailed(Exception exception, string step);
}
