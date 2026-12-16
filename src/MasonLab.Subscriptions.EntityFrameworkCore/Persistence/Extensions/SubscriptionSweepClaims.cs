using MasonLab.Subscriptions.Application.Lifecycle.Services;
using MasonLab.Subscriptions.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;

/// <summary>
/// Lets several background workers sweep due subscriptions without taking the same one: each claims a batch for a lease,
/// applies <see cref="SubscriptionSweep"/>, sets the next review and saves, which releases the claim.
/// </summary>
public static class SubscriptionSweepClaims
{
    /// <summary>
    /// Claims up to <paramref name="take"/> subscriptions due at <paramref name="now"/> (their <see cref="Subscription.RenewalAt"/>
    /// passed) that no live claim holds, for <paramref name="lease"/>, and loads them tracked. A worker that dies leaves its
    /// claim to lapse.
    /// </summary>
    /// <param name="context">Your context, with <see cref="SubscriptionModelBuilderExtensions.ApplySubscriptionModel"/> applied.</param>
    /// <param name="now">The sweep instant (UTC).</param>
    /// <param name="lease">How long the claim holds: longer than one batch takes.</param>
    /// <param name="take">The batch size.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The claimed subscriptions, oldest review first.</returns>
    public static async Task<IReadOnlyList<Subscription>> ClaimDueAsync(
        this DbContext context, DateTime now, TimeSpan lease, int take, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lease, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);

        var claimedUntil = now + lease;
        var ids = await Due(context, now)
            .OrderBy(s => s.RenewalAt)
            .Select(s => s.Id)
            .Take(take)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (ids.Count == 0)
        {
            return [];
        }

        // The claim is taken in one statement that rechecks the condition, so two workers never both win a row. Only
        // the claim column changes, so the revision a later save checks is unaffected.
        await Due(context, now)
            .Where(s => ids.Contains(s.Id))
            .ExecuteUpdateAsync(
                set => set.SetProperty(s => EF.Property<DateTime?>(s, SubscriptionModelBuilderExtensions.ClaimedUntilProperty), claimedUntil),
                cancellationToken)
            .ConfigureAwait(false);

        return await context.Set<Subscription>()
            .IgnoreQueryFilters([SubscriptionModelBuilderExtensions.SubscriberFilterName])
            .Where(s => ids.Contains(s.Id)
                && EF.Property<DateTime?>(s, SubscriptionModelBuilderExtensions.ClaimedUntilProperty) == claimedUntil)
            .OrderBy(s => s.RenewalAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Releases the claim on a subscription this worker loaded, as part of its next save.</summary>
    /// <param name="context">Your context.</param>
    /// <param name="subscription">A tracked subscription.</param>
    public static void ReleaseClaim(this DbContext context, Subscription subscription)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Entry(subscription).Property<DateTime?>(SubscriptionModelBuilderExtensions.ClaimedUntilProperty).CurrentValue = null;
    }

    private static IQueryable<Subscription> Due(DbContext context, DateTime now) =>
        context.Set<Subscription>().IgnoreQueryFilters([SubscriptionModelBuilderExtensions.SubscriberFilterName]).Where(s => s.RenewalAt <= now
            && (EF.Property<DateTime?>(s, SubscriptionModelBuilderExtensions.ClaimedUntilProperty) == null
                || EF.Property<DateTime?>(s, SubscriptionModelBuilderExtensions.ClaimedUntilProperty) <= now));
}
