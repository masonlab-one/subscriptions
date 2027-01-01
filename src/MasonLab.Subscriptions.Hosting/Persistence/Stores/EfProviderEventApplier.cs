using MasonLab.Subscriptions.Application.Billing.Services;
using MasonLab.Subscriptions.Application.Invoices.Services;
using MasonLab.Subscriptions.Application.Lifecycle.Services;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Application.Providers.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using MasonLab.Subscriptions.Hosting.Application.Interfaces;
using MasonLab.Subscriptions.Hosting.Application.Models;
using MasonLab.Subscriptions.Hosting.Persistence.Queries;
using MasonLab.Subscriptions.SharedKernel.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MasonLab.Subscriptions.Hosting.Persistence.Stores;

/// <summary>
/// The default applier, on the EF Core tables: follows the provider's subscription report, records paid orders against
/// an invoice for their period, and settles disputes under <see cref="SubscriptionHostingOptions.LostDisputePolicy"/>.
/// Each event is applied in one save, so a failure leaves nothing half done.
/// </summary>
/// <typeparam name="TContext">Your context, with the subscription model applied.</typeparam>
/// <param name="contexts">Your context factory.</param>
/// <param name="options">Hosting options.</param>
/// <param name="time">The clock.</param>
public sealed class EfProviderEventApplier<TContext>(
    IDbContextFactory<TContext> contexts,
    IOptions<SubscriptionHostingOptions> options,
    TimeProvider time) : IProviderEventApplier
    where TContext : DbContext
{
    private readonly SubscriptionHostingOptions _options = options.Value;

    /// <inheritdoc />
    public async Task<WebhookApplyResult> ApplyAsync(ProviderEvent providerEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(providerEvent);
        var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var result = providerEvent.Facts.Kind switch
            {
                PaymentEventKind.Subscription => await FollowAsync(context, providerEvent, cancellationToken).ConfigureAwait(false),
                PaymentEventKind.OrderPaid => await RecordOrderAsync(context, providerEvent, cancellationToken).ConfigureAwait(false),
                PaymentEventKind.Dispute => await SettleDisputeAsync(context, providerEvent, cancellationToken).ConfigureAwait(false),
                _ => WebhookApplyResult.Ignored($"{providerEvent.Facts.Kind} events are not applied here."),
            };
            if (result.Outcome == WebhookOutcome.Applied)
            {
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            return result;
        }
    }

    private async Task<WebhookApplyResult> FollowAsync(DbContext context, ProviderEvent providerEvent, CancellationToken cancellationToken)
    {
        if (providerEvent.State is not { } state)
        {
            return WebhookApplyResult.Failed("The event names no provider subscription to read back.");
        }

        var subscription = await FindAsync(context, providerEvent.Provider, state.SubscriptionId, state.LocalSubscriptionId, cancellationToken).ConfigureAwait(false);
        if (subscription is null)
        {
            return WebhookApplyResult.Unmatched($"No subscription is bound to {providerEvent.Provider} subscription {state.SubscriptionId}.");
        }

        if (await ProviderPriceLookup.CheckFirstReportAsync(context, subscription, providerEvent.Provider, state, cancellationToken)
            .ConfigureAwait(false) is { } unlinked)
        {
            return WebhookApplyResult.From(unlinked);
        }

        if (subscription.ProviderSubscriptionId is null
            && subscription.BindProvider(providerEvent.Provider, state.CustomerId, state.SubscriptionId) is { } notBound)
        {
            return WebhookApplyResult.From(notBound);
        }

        return await ApplyStateAsync(context, subscription, state, ProviderSyncMode.Event, cancellationToken).ConfigureAwait(false) is { } refused
            ? refused
            : WebhookApplyResult.Applied;
    }

    private async Task<WebhookApplyResult> RecordOrderAsync(DbContext context, ProviderEvent providerEvent, CancellationToken cancellationToken)
    {
        if (providerEvent.Facts.Order is not { } order)
        {
            return WebhookApplyResult.Failed("The event carries no order.");
        }

        var reference = Payment.Normalize(order.OrderId);
        if (await context.Set<Payment>().IgnoreQueryFilters([SubscriptionModelBuilderExtensions.SubscriberFilterName])
            .AnyAsync(p => p.Provider == providerEvent.Provider && p.NormalizedReference == reference, cancellationToken).ConfigureAwait(false))
        {
            return WebhookApplyResult.Applied;
        }

        var subscription = await FindAsync(context, providerEvent.Provider, order.SubscriptionId, order.LocalSubscriptionId, cancellationToken).ConfigureAwait(false);
        if (subscription is null)
        {
            return WebhookApplyResult.Unmatched($"No subscription is bound to {providerEvent.Provider} subscription {order.SubscriptionId}.");
        }

        if (providerEvent.State is { } reported
            && await ProviderPriceLookup.CheckFirstReportAsync(context, subscription, providerEvent.Provider, reported, cancellationToken)
                .ConfigureAwait(false) is { } unlinked)
        {
            return WebhookApplyResult.From(unlinked);
        }

        var plan = await context.Set<Plan>().SingleAsync(p => p.Id == subscription.PlanId, cancellationToken).ConfigureAwait(false);
        var invoice = await OpenInvoiceForAsync(context, subscription.Id, order, cancellationToken).ConfigureAwait(false);
        if (invoice is null)
        {
            var price = subscription.PriceId is { } priceId
                ? await context.Set<Price>().SingleOrDefaultAsync(p => p.Id == priceId, cancellationToken).ConfigureAwait(false)
                : null;
            var issued = ProviderPayments.InvoiceOrder(order, subscription, plan, price);
            if (!issued.IsSuccess)
            {
                return WebhookApplyResult.From(issued.Error!);
            }

            invoice = issued.Value!;
            if (await context.AssignInvoiceNumberAsync(invoice, _options.InvoiceNumberPrefix, cancellationToken).ConfigureAwait(false) is { } unnumbered)
            {
                return WebhookApplyResult.From(unnumbered);
            }

            context.Add(invoice);
        }

        if (order.NetAmountMinor == 0)
        {
            // A fully discounted period: nothing was paid, so there is no payment to record.
            if (ManualBilling.SettleZeroTotal(subscription, invoice, order.PaidAt) is { } unsettled)
            {
                return WebhookApplyResult.From(unsettled);
            }
        }
        else
        {
            var payment = ProviderPayments.RecordOrder(order, invoice, providerEvent.Provider, _options.ProviderPaymentMethod);
            if (!payment.IsSuccess)
            {
                return WebhookApplyResult.From(payment.Error!);
            }

            context.Add(payment.Value!);
        }

        if (order.PeriodEnd > subscription.PeriodEnd
            && SubscriptionLifecycle.Pay(subscription, order.PaidAt, order.PeriodEnd) is { } notPaid)
        {
            return WebhookApplyResult.From(notPaid);
        }

        if (providerEvent.State is { } state
            && await ApplyStateAsync(context, subscription, state, ProviderSyncMode.Event, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        await ScheduleAsync(context, subscription, cancellationToken).ConfigureAwait(false);
        return WebhookApplyResult.Applied;
    }

    private async Task<WebhookApplyResult> SettleDisputeAsync(DbContext context, ProviderEvent providerEvent, CancellationToken cancellationToken)
    {
        if (providerEvent.Facts.Dispute is not { } dispute)
        {
            return WebhookApplyResult.Failed("The event carries no dispute.");
        }

        var reference = Payment.Normalize(dispute.OrderId);
        var payment = await context.Set<Payment>().IgnoreQueryFilters([SubscriptionModelBuilderExtensions.SubscriberFilterName])
            .SingleOrDefaultAsync(p => p.Provider == providerEvent.Provider && p.NormalizedReference == reference, cancellationToken)
            .ConfigureAwait(false);
        if (payment is null)
        {
            return WebhookApplyResult.Unmatched($"No {providerEvent.Provider} payment has reference {dispute.OrderId}.");
        }

        switch (dispute.Outcome)
        {
            case DisputeOutcome.Open when payment.Status == PaymentStatus.Received:
                payment.MarkDisputed(dispute.At);
                break;
            case DisputeOutcome.Won when payment.Status == PaymentStatus.Disputed:
                payment.ClearDispute();
                break;
            case DisputeOutcome.Lost when payment.Status != PaymentStatus.DisputeLost:
                payment.MarkDisputeLost(dispute.At);
                if (await ApplyLostDisputePolicyAsync(context, payment, cancellationToken).ConfigureAwait(false) is { } refused)
                {
                    return refused;
                }

                break;
        }

        return WebhookApplyResult.Applied;
    }

    private async Task<WebhookApplyResult?> ApplyLostDisputePolicyAsync(DbContext context, Payment payment, CancellationToken cancellationToken)
    {
        if (_options.LostDisputePolicy == LostDisputePolicy.Flag)
        {
            return null;
        }

        var subscriptionId = await context.Set<Invoice>().IgnoreQueryFilters([SubscriptionModelBuilderExtensions.SubscriberFilterName])
            .Where(i => i.Id == payment.InvoiceId)
            .Select(i => i.SubscriptionId)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (subscriptionId is not { } id)
        {
            return null;
        }

        var subscription = await Subscriptions(context).SingleAsync(s => s.Id == id, cancellationToken).ConfigureAwait(false);
        if (subscription.State is SubscriptionState.Locked)
        {
            return null;
        }

        var refused = _options.LostDisputePolicy == LostDisputePolicy.End ? subscription.End() : subscription.Lock(LockReason.DisputeLost);
        if (refused is not null)
        {
            return WebhookApplyResult.From(refused);
        }

        await ScheduleAsync(context, subscription, cancellationToken).ConfigureAwait(false);
        return null;
    }

    private async Task<WebhookApplyResult?> ApplyStateAsync(
        DbContext context, Subscription subscription, ProviderSubscriptionState state, ProviderSyncMode mode, CancellationToken cancellationToken)
    {
        if (!subscription.IsNewerProviderReport(state.ModifiedAt))
        {
            // Older than, or the same as, the report already applied.
            return null;
        }

        var now = time.GetUtcNow().UtcDateTime;
        await ProviderPriceLookup.FollowAsync(context, subscription, state, mode, cancellationToken).ConfigureAwait(false);
        var plan = await context.Set<Plan>().SingleAsync(p => p.Id == subscription.PlanId, cancellationToken).ConfigureAwait(false);
        var refusedPayment = await Invoices(context)
            .AnyAsync(i => i.SubscriptionId == subscription.Id && i.Status == InvoiceStatus.Open && i.DueAt <= now, cancellationToken)
            .ConfigureAwait(false);
        var outcome = ProviderStateSync.Apply(subscription, plan, state, mode, subscription.ProviderModifiedAt is null, refusedPayment, now);
        if (!outcome.IsSuccess)
        {
            return WebhookApplyResult.From(outcome.Error!);
        }

        subscription.RecordProviderReport(state.ModifiedAt);
        await ScheduleAsync(context, subscription, cancellationToken).ConfigureAwait(false);
        return null;
    }

    private async Task ScheduleAsync(DbContext context, Subscription subscription, CancellationToken cancellationToken)
    {
        var open = await Invoices(context)
            .Where(i => i.SubscriptionId == subscription.Id && i.Status == InvoiceStatus.Open)
            .Select(i => new { i.PeriodStart, i.DueAt })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var openDueAt = SubscriptionSchedule.OpenInvoiceDueAt(subscription, open.Select(i => (i.PeriodStart, i.DueAt)));
        subscription.ScheduleReview(SubscriptionSchedule.NextReviewAt(subscription, openDueAt, _options.Dials));
    }

    private static async Task<Invoice?> OpenInvoiceForAsync(DbContext context, Guid subscriptionId, ProviderOrder order, CancellationToken cancellationToken)
    {
        var open = await Invoices(context)
            .Where(i => i.SubscriptionId == subscriptionId && i.Status == InvoiceStatus.Open)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return open.FirstOrDefault(i => BillingPeriods.IsSameBoundary(i.PeriodStart, order.PeriodStart)
            && string.Equals(i.Currency, order.Currency, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<Subscription?> FindAsync(
        DbContext context, string provider, string providerSubscriptionId, Guid? localSubscriptionId, CancellationToken cancellationToken)
    {
        var bound = await Subscriptions(context)
            .FindBoundToAsync(provider, providerSubscriptionId, cancellationToken)
            .ConfigureAwait(false);
        if (bound is not null || localSubscriptionId is not { } id)
        {
            return bound;
        }

        // The first event for a new provider subscription: found by the id the checkout stamped, and not yet bound elsewhere.
        return await Subscriptions(context)
            .SingleOrDefaultAsync(s => s.Id == id && s.ProviderSubscriptionId == null, cancellationToken)
            .ConfigureAwait(false);
    }

    private static IQueryable<Subscription> Subscriptions(DbContext context) =>
        context.Set<Subscription>().IgnoreQueryFilters([SubscriptionModelBuilderExtensions.SubscriberFilterName]);

    private static IQueryable<Invoice> Invoices(DbContext context) =>
        context.Set<Invoice>().IgnoreQueryFilters([SubscriptionModelBuilderExtensions.SubscriberFilterName]);
}
