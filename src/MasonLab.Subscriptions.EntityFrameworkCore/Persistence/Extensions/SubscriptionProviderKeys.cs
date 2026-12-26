using MasonLab.Subscriptions.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;

/// <summary>
/// Finds a subscription by the provider's subscription id through the indexed <see cref="SubscriptionModelBuilderExtensions.ProviderKeyProperty"/>,
/// and fills that key for rows saved before it held a hash.
/// </summary>
public static class SubscriptionProviderKeys
{
    /// <summary>The subscription bound to <paramref name="providerSubscriptionId"/> at <paramref name="provider"/>, found by its indexed key.</summary>
    /// <param name="subscriptions">Your subscriptions.</param>
    /// <param name="provider">The provider's name.</param>
    /// <param name="providerSubscriptionId">The provider's subscription id.</param>
    /// <returns>The query, narrowed to that subscription.</returns>
    public static IQueryable<Subscription> WhereBoundTo(this IQueryable<Subscription> subscriptions, string provider, string providerSubscriptionId)
    {
        ArgumentNullException.ThrowIfNull(subscriptions);
        var key = SubscriptionModelBuilderExtensions.ProviderKeyFor(provider, providerSubscriptionId);
        return subscriptions.Where(s => EF.Property<string?>(s, SubscriptionModelBuilderExtensions.ProviderKeyProperty) == key
            && s.Provider == provider
            && s.ProviderSubscriptionId == providerSubscriptionId);
    }

    /// <summary>
    /// The subscription bound to <paramref name="providerSubscriptionId"/> at <paramref name="provider"/>: first by its
    /// indexed key, then, for a row saved by 0.2 whose key <see cref="RefreshProviderKeysAsync"/> has not rewritten yet,
    /// by the full id (unindexed, so slower). Saving a subscription found the second way rewrites its key.
    /// </summary>
    /// <param name="subscriptions">Your subscriptions.</param>
    /// <param name="provider">The provider's name.</param>
    /// <param name="providerSubscriptionId">The provider's subscription id.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The subscription, or null when none is bound to it.</returns>
    public static async Task<Subscription?> FindBoundToAsync(
        this IQueryable<Subscription> subscriptions, string provider, string providerSubscriptionId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subscriptions);
        var bound = await subscriptions.WhereBoundTo(provider, providerSubscriptionId)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return bound ?? await subscriptions
            .Where(s => s.Provider == provider && s.ProviderSubscriptionId == providerSubscriptionId)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Rewrites <see cref="SubscriptionModelBuilderExtensions.ProviderKeyProperty"/> as a hash on every bound subscription
    /// that still holds the plain <c>provider:id</c> of 0.2 and earlier. Run it once after the migration that shortens the
    /// column, so lookups use the index; until then <see cref="FindBoundToAsync"/> still finds those rows by their full
    /// id. Safe to run again.
    /// </summary>
    /// <param name="context">Your context, with <see cref="SubscriptionModelBuilderExtensions.ApplySubscriptionModel"/> applied.</param>
    /// <param name="batchSize">How many subscriptions each save covers.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>How many subscriptions were rewritten.</returns>
    public static async Task<int> RefreshProviderKeysAsync(this DbContext context, int batchSize = 500, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
        var rewritten = 0;
        var skip = 0;
        while (true)
        {
            // Rows stay in the set once rewritten, so a stable order pages through every one.
            var batch = await context.Set<Subscription>()
                .IgnoreQueryFilters()
                .Where(s => s.ProviderSubscriptionId != null)
                .OrderBy(s => s.Id)
                .Skip(skip)
                .Take(batchSize)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (batch.Count == 0)
            {
                return rewritten;
            }

            foreach (var subscription in batch)
            {
                var key = context.Entry(subscription).Property<string?>(SubscriptionModelBuilderExtensions.ProviderKeyProperty);
                var hashed = SubscriptionModelBuilderExtensions.ProviderKeyFor(subscription.Provider, subscription.ProviderSubscriptionId!);
                if (key.CurrentValue != hashed)
                {
                    key.CurrentValue = hashed;
                    rewritten++;
                }
            }

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            context.ChangeTracker.Clear();
            skip += batchSize;
        }
    }
}
