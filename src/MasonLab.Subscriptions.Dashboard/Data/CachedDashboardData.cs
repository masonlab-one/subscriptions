using MasonLab.Subscriptions.Dashboard.Data.Models;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace MasonLab.Subscriptions.Dashboard.Data;

/// <summary>
/// Keeps the overview's numbers and each list's tab counts in the app's <see cref="HybridCache"/> (in memory, and in the
/// distributed cache such as Redis when the app has one) for a short time. Rows, searches and detail pages are always
/// read live. A read marked fresh (the Refresh button) skips the cache and stores the new numbers.
/// Requests that miss the cache together share one read, which goes on for the others when the request that started it
/// ends. So that read gets a service scope of its own and never uses the request's.
/// </summary>
internal sealed class CachedDashboardData(
    IDashboardData inner,
    IServiceScopeFactory scopes,
    Func<IServiceProvider, IDashboardData> live,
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
            (scopes, live),
            static async (state, ct) =>
            {
                var scope = state.scopes.CreateAsyncScope();
                await using var _ = scope.ConfigureAwait(false);
                return await state.live(scope.ServiceProvider).OverviewAsync(ct).ConfigureAwait(false);
            },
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
            (scopes, live, list, query, time),
            static async (state, ct) =>
            {
                var scope = state.scopes.CreateAsyncScope();
                await using var _ = scope.ConfigureAwait(false);
                var asOf = state.time.GetUtcNow().UtcDateTime;
                var counts = await state.live(scope.ServiceProvider).CountsAsync(state.list, state.query, ct).ConfigureAwait(false);
                return new CachedCounts(asOf, new Dictionary<string, int>(counts, StringComparer.Ordinal));
            },
            Options, Tags, cancellationToken).ConfigureAwait(false);
        return query with { Counts = cached.Counts, CountsAsOf = cached.AsOf };
    }
}
