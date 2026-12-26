using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Application.Providers.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;
using Microsoft.EntityFrameworkCore;

namespace MasonLab.Subscriptions.Hosting.Persistence.Queries;

/// <summary>
/// Finds your prices for the provider prices a report names, moves the subscription to the current one and schedules
/// the pending one.
/// </summary>
internal static class ProviderPriceLookup
{
    public static async Task<ProviderSyncOutcome> FollowAsync(
        DbContext context, Subscription subscription, ProviderSubscriptionState state, ProviderSyncMode mode, CancellationToken cancellationToken)
    {
        var followed = await FollowCurrentAsync(context, subscription, state, mode, cancellationToken).ConfigureAwait(false);
        var pendingPrice = state.PendingChange?.ProviderPriceId is { } pendingId
            ? ProviderPlanSync.FindPrice(
                await context.Set<Price>().ToListAsync(cancellationToken).ConfigureAwait(false), subscription.Provider, pendingId)
            : null;
        return Combine(followed, ProviderPlanSync.ApplyPending(subscription, pendingPrice, state, mode));
    }

    private static async Task<ProviderSyncOutcome> FollowCurrentAsync(
        DbContext context, Subscription subscription, ProviderSubscriptionState state, ProviderSyncMode mode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(state.ProductId))
        {
            return ProviderSyncOutcome.Unchanged;
        }

        // The usual case: the provider still bills the price the subscription holds.
        var current = subscription.PriceId is { } priceId
            ? await context.Set<Price>().SingleOrDefaultAsync(p => p.Id == priceId, cancellationToken).ConfigureAwait(false)
            : null;
        var price = current is not null && ProviderPlanSync.FindPrice([current], subscription.Provider, state.ProductId) is not null
            ? current
            : ProviderPlanSync.FindPrice(
                await context.Set<Price>().ToListAsync(cancellationToken).ConfigureAwait(false), subscription.Provider, state.ProductId);
        return ProviderPlanSync.Apply(subscription, price, state, mode);
    }

    public static ProviderSyncOutcome Combine(ProviderSyncOutcome first, ProviderSyncOutcome second)
    {
        if (first == ProviderSyncOutcome.Drift || second == ProviderSyncOutcome.Drift)
        {
            return ProviderSyncOutcome.Drift;
        }

        return first == ProviderSyncOutcome.Changed || second == ProviderSyncOutcome.Changed ? ProviderSyncOutcome.Changed : ProviderSyncOutcome.Unchanged;
    }
}
