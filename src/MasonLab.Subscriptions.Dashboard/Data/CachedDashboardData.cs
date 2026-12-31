using MasonLab.Subscriptions.Dashboard.Data.Models;
using Microsoft.Extensions.Caching.Hybrid;

namespace MasonLab.Subscriptions.Dashboard.Data;

/// <summary>
/// Keeps the overview's numbers and each list's tab counts in the app's <see cref="HybridCache"/> (in memory, and in the
/// distributed cache such as Redis when the app has one) for a short time. Rows, searches and detail pages are always
/// read live. A read marked fresh (the Refresh button) skips the cache and stores the new numbers.
/// </summary>
internal sealed class CachedDashboardData(
    IDashboardData inner,
    HybridCache cache,
    DashboardCacheSettings settings,
    DashboardRequest request,
    TimeProvider time) : IDashboardData
{
    internal const string Prefix = "masonlab-subscriptions-dashboard";

    private static readonly string[] Tags = [Prefix];

    private HybridCacheEntryOptions Options => new()
    {
        Expiration = settings.Duration,
        LocalCacheExpiration = settings.Duration,
        Flags = request.Fresh
            ? HybridCacheEntryFlags.DisableLocalCacheRead | HybridCacheEntryFlags.DisableDistributedCacheRead
            : HybridCacheEntryFlags.None,
    };

    public async Task<Overview> OverviewAsync(CancellationToken cancellationToken) =>
        await cache.GetOrCreateAsync(
            $"{Prefix}:overview",
            inner,
            static async (data, ct) => await data.OverviewAsync(ct).ConfigureAwait(false),
            Options, Tags, cancellationToken).ConfigureAwait(false);

    public Task<IReadOnlyDictionary<string, int>> CountsAsync(DashboardList list, ListQuery query, CancellationToken cancellationToken) =>
        inner.CountsAsync(list, query, cancellationToken);

    public async Task<ListPage<SubscriberRow>> SubscribersAsync(ListQuery query, CancellationToken cancellationToken) =>
        await inner.SubscribersAsync(await WithCountsAsync(DashboardList.Subscribers, query, cancellationToken).ConfigureAwait(false), cancellationToken)
            .ConfigureAwait(false);

    public Task<SubscriberDetail?> SubscriberAsync(Guid id, CancellationToken cancellationToken) =>
        inner.SubscriberAsync(id, cancellationToken);

    public async Task<ListPage<InvoiceRow>> InvoicesAsync(ListQuery query, CancellationToken cancellationToken) =>
        await inner.InvoicesAsync(await WithCountsAsync(DashboardList.Invoices, query, cancellationToken).ConfigureAwait(false), cancellationToken)
            .ConfigureAwait(false);

    public async Task<ListPage<PaymentRow>> PaymentsAsync(ListQuery query, CancellationToken cancellationToken) =>
        await inner.PaymentsAsync(await WithCountsAsync(DashboardList.Payments, query, cancellationToken).ConfigureAwait(false), cancellationToken)
            .ConfigureAwait(false);

    public Task<IReadOnlyList<ProviderView>> ProvidersAsync(CancellationToken cancellationToken) =>
        inner.ProvidersAsync(cancellationToken);

    public async Task<WebhookPage> WebhooksAsync(ListQuery query, CancellationToken cancellationToken) =>
        await inner.WebhooksAsync(await WithCountsAsync(DashboardList.Webhooks, query, cancellationToken).ConfigureAwait(false), cancellationToken)
            .ConfigureAwait(false);

    public Task<WebhookDetail?> WebhookAsync(Guid id, CancellationToken cancellationToken) =>
        inner.WebhookAsync(id, cancellationToken);

    // Searches are read live: their counts change with every letter typed and would fill the cache.
    private async Task<ListQuery> WithCountsAsync(DashboardList list, ListQuery query, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            return query;
        }

        var cached = await cache.GetOrCreateAsync(
            $"{Prefix}:counts:{list}:{query.Provider}",
            (inner, list, query, time),
            static async (state, ct) => new CachedCounts(
                state.time.GetUtcNow().UtcDateTime,
                new Dictionary<string, int>(await state.inner.CountsAsync(state.list, state.query, ct).ConfigureAwait(false), StringComparer.Ordinal)),
            Options, Tags, cancellationToken).ConfigureAwait(false);
        return query with { Counts = cached.Counts, CountsAsOf = cached.AsOf };
    }
}
