using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Providers.Services;

/// <summary>
/// Follows the price and quantity a payment provider bills, so a plan or seat change made there (by your call, or by
/// the subscriber in the provider's portal) reaches the subscription. Run it before <see cref="ProviderStateSync"/>.
/// </summary>
public static class ProviderPlanSync
{
    /// <summary>Finds your price that lists <paramref name="providerPriceId"/> for <paramref name="provider"/>.</summary>
    /// <param name="prices">Your prices to look in.</param>
    /// <param name="provider">The provider's name.</param>
    /// <param name="providerPriceId">The provider's price id from its report.</param>
    /// <returns>The price, or null when none lists it (or the id is null).</returns>
    public static Price? FindPrice(IEnumerable<Price> prices, string provider, string? providerPriceId)
    {
        ArgumentNullException.ThrowIfNull(prices);
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        if (string.IsNullOrWhiteSpace(providerPriceId))
        {
            return null;
        }

        return prices.FirstOrDefault(p => p.ProviderPriceIds.TryGetValue(provider, out var id)
            && string.Equals(id, providerPriceId, StringComparison.Ordinal));
    }

    /// <summary>
    /// Checks the first report of a provider subscription before it is bound or applied: its product must be linked to
    /// one of your prices, or the plan it pays for is unknown. A report without a product passes, as does one for a
    /// subscription that already follows this provider subscription or is active and bound to it.
    /// </summary>
    /// <param name="subscription">Your subscription, before <see cref="Subscription.BindProvider"/> when the report binds it.</param>
    /// <param name="price">Your price that lists the reported product (see <see cref="FindPrice"/>), or null.</param>
    /// <param name="state">The provider's report.</param>
    /// <returns>Null, or a conflict that names the product to link.</returns>
    public static SubscriptionError? CheckFirstReport(Subscription subscription, Price? price, ProviderSubscriptionState state)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(state);
        if (price is not null || string.IsNullOrWhiteSpace(state.ProductId) || !IsFirstReport(subscription))
        {
            return null;
        }

        return SubscriptionError.Conflict(
            $"Provider product {state.ProductId} is linked to no price. Link it with {nameof(Price.SetProviderPriceIds)}, then apply the report again.");
    }

    /// <summary>
    /// Moves the subscription to <paramref name="price"/> and the reported quantity, held as reported even outside the
    /// price's fewest and most units, since that is what the provider bills. A reconciliation only reports the
    /// difference as <see cref="ProviderSyncOutcome.Drift"/>, since a move can take features away.
    /// </summary>
    /// <param name="subscription">Your subscription.</param>
    /// <param name="price">
    /// Your price that lists the provider's reported price id (see <see cref="FindPrice"/>); null leaves the
    /// subscription alone, as a provider price you have not linked to any price is not followed.
    /// </param>
    /// <param name="state">The provider's report.</param>
    /// <param name="mode">Whether the report came from an event or a reconciliation.</param>
    /// <returns>Changed, unchanged or drift.</returns>
    public static ProviderSyncOutcome Apply(Subscription subscription, Price? price, ProviderSubscriptionState state, ProviderSyncMode mode)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(state);
        if (price is null)
        {
            return ProviderSyncOutcome.Unchanged;
        }

        var quantity = Reported(price, state.Quantity, subscription.Quantity);
        if (price.Id == subscription.PriceId && quantity == subscription.Quantity)
        {
            return ProviderSyncOutcome.Unchanged;
        }

        if (mode == ProviderSyncMode.Reconciliation)
        {
            return ProviderSyncOutcome.Drift;
        }

        if (price.Id != subscription.PriceId)
        {
            subscription.ChangePlan(price.PlanId, price, quantity);
        }

        // The provider bills the units it reports, even beyond your price's fewest or most: hold them as reported.
        if (subscription.Quantity != quantity)
        {
            // Reported never returns less than one for a per-unit price, so this cannot be refused.
            subscription.ChangeQuantity(quantity);
        }

        return ProviderSyncOutcome.Changed;
    }

    /// <summary>
    /// Schedules the change the provider holds for the renewal (<see cref="ProviderSubscriptionState.PendingChange"/>)
    /// on the subscription, so it shows before it takes effect. Run it after <see cref="Apply"/>, which withdraws a
    /// scheduled quantity when it moves the quantity. A change waiting for a payment is not scheduled: it applies when
    /// paid, and a later report shows it. A change withdrawn at the provider is not withdrawn here; the subscription
    /// follows the provider's price and quantity at the renewal. A reconciliation only reports a difference as
    /// <see cref="ProviderSyncOutcome.Drift"/>.
    /// </summary>
    /// <param name="subscription">Your subscription.</param>
    /// <param name="pendingPrice">
    /// Your price that lists the pending change's provider price id (see <see cref="FindPrice"/>); null when the
    /// change keeps the price, or when it names a provider price you have not linked, which is not followed.
    /// </param>
    /// <param name="state">The provider's report.</param>
    /// <param name="mode">Whether the report came from an event or a reconciliation.</param>
    /// <returns>Changed, unchanged or drift.</returns>
    public static ProviderSyncOutcome ApplyPending(
        Subscription subscription, Price? pendingPrice, ProviderSubscriptionState state, ProviderSyncMode mode)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(state);
        if (state.PendingChange is not { AwaitingPayment: false } pending)
        {
            return ProviderSyncOutcome.Unchanged;
        }

        if (pending.ProviderPriceId is not null && pendingPrice?.Id != subscription.PriceId)
        {
            if (pendingPrice is null)
            {
                return ProviderSyncOutcome.Unchanged;
            }

            var quantity = Reported(pendingPrice, pending.Quantity ?? state.Quantity, subscription.Quantity);
            if (subscription.PendingPriceId == pendingPrice.Id && subscription.PendingQuantity == quantity)
            {
                return ProviderSyncOutcome.Unchanged;
            }

            return Schedule(mode, () => subscription.ScheduleChange(pendingPrice.Id, quantity));
        }

        if (pending.Quantity is not { } seats || seats == subscription.Quantity
            || (subscription.PendingPriceId is null && subscription.PendingQuantity == seats))
        {
            return ProviderSyncOutcome.Unchanged;
        }

        return Schedule(mode, () => subscription.ScheduleQuantity(seats));
    }

    // An active subscription bound before its first report was already sold, so it is left alone.
    private static bool IsFirstReport(Subscription subscription) =>
        subscription.ProviderModifiedAt is null
        && (subscription.ProviderSubscriptionId is null || subscription.State != SubscriptionState.Active);

    // The units the provider reports on a per-unit price, as reported; without a report, the current units fitted to the price.
    private static int? Reported(Price price, int? reported, int? current) =>
        price.IsPerUnit && reported is > 0 ? reported : price.FitQuantity(reported ?? current);

    // The subscription refuses a schedule it cannot hold (one ending at period end has no renewal); the provider's
    // report at the renewal then carries the outcome.
    private static ProviderSyncOutcome Schedule(ProviderSyncMode mode, Func<SubscriptionError?> schedule)
    {
        if (mode == ProviderSyncMode.Reconciliation)
        {
            return ProviderSyncOutcome.Drift;
        }

        return schedule() is null ? ProviderSyncOutcome.Changed : ProviderSyncOutcome.Unchanged;
    }
}
