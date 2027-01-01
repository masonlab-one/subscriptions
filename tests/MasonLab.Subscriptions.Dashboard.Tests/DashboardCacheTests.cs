using System.Net;
using System.Text.Json;
using AwesomeAssertions;
using MasonLab.Subscriptions.Dashboard.Data;
using MasonLab.Subscriptions.Dashboard.Data.Models;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Tests;
using MasonLab.Subscriptions.SharedKernel.Enums;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;

namespace MasonLab.Subscriptions.Dashboard.Tests;

/// <summary>With CacheCounts the overview and tab counts come from the cache until Refresh; rows stay live.</summary>
public sealed class DashboardCacheTests : IAsyncDisposable
{
    private readonly SqliteDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return _database.DisposeAsync();
    }

    [Fact]
    public async Task Overview_numbers_are_cached_until_a_fresh_read()
    {
        await AddAsync("org-1");
        await using var app = await StartAsync(cache: true);
        var client = app.GetTestClient();

        var first = await ActiveAsync(client, "api/overview");
        await AddAsync("org-2");
        var cached = await ActiveAsync(client, "api/overview");
        var fresh = await ActiveAsync(client, "api/overview?fresh=1");
        var afterFresh = await ActiveAsync(client, "api/overview");

        first.Should().Be(1);
        cached.Should().Be(1);
        fresh.Should().Be(2);
        afterFresh.Should().Be(2);
    }

    [Fact]
    public async Task Tab_counts_are_cached_with_their_time_while_rows_and_searches_stay_live()
    {
        await AddAsync("org-1");
        await using var app = await StartAsync(cache: true);
        var client = app.GetTestClient();
        await client.GetStringAsync("/subscriptions/api/subscribers", Ct);
        await AddAsync("org-2");

        using var cached = JsonDocument.Parse(await client.GetStringAsync("/subscriptions/api/subscribers", Ct));
        using var searched = JsonDocument.Parse(await client.GetStringAsync("/subscriptions/api/subscribers?q=org", Ct));
        using var fresh = JsonDocument.Parse(await client.GetStringAsync("/subscriptions/api/subscribers?fresh=1", Ct));

        cached.RootElement.GetProperty("counts").GetProperty("Active").GetInt32().Should().Be(1);
        cached.RootElement.GetProperty("total").GetInt32().Should().Be(2, "rows and totals are read live");
        cached.RootElement.GetProperty("countsAsOf").GetString().Should().EndWith("Z");
        searched.RootElement.GetProperty("counts").GetProperty("Active").GetInt32().Should().Be(2);
        searched.RootElement.GetProperty("countsAsOf").ValueKind.Should().Be(JsonValueKind.Null);
        fresh.RootElement.GetProperty("counts").GetProperty("Active").GetInt32().Should().Be(2);
    }

    [Fact]
    public async Task A_shared_overview_read_outlives_the_request_that_started_it()
    {
        await AddAsync("org-1");
        var contexts = new HeldContexts(_database);
        await using var app = await StartAsync(cache: true, services => services.AddSingleton<IDbContextFactory<BillingContext>>(contexts));
        using var leaves = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await using var stays = app.Services.CreateAsyncScope();
        Task<Overview> first, second;
        await using (var started = app.Services.CreateAsyncScope())
        {
            first = started.ServiceProvider.GetRequiredService<IDashboardData>().OverviewAsync(leaves.Token);
            await contexts.Asked.WaitAsync(Ct);
            second = stays.ServiceProvider.GetRequiredService<IDashboardData>().OverviewAsync(Ct);
            await leaves.CancelAsync();
            await ((Func<Task>)(() => first)).Should().ThrowAsync<OperationCanceledException>();
        }

        contexts.Release();

        (await second).States["Active"].Should().Be(1);
        contexts.Created.Should().Be(1, "both requests share one read");
    }

    [Fact]
    public async Task Without_CacheCounts_every_read_is_live_and_says_no_cache_time()
    {
        await AddAsync("org-1");
        await using var app = await StartAsync(cache: false);
        var client = app.GetTestClient();
        await ActiveAsync(client, "api/overview");
        await AddAsync("org-2");

        (await ActiveAsync(client, "api/overview")).Should().Be(2);
        using var list = JsonDocument.Parse(await client.GetStringAsync("/subscriptions/api/subscribers", Ct));
        list.RootElement.GetProperty("countsAsOf").ValueKind.Should().Be(JsonValueKind.Null);
        app.Services.CreateScope().ServiceProvider.GetRequiredService<IDashboardData>()
            .Should().BeOfType<EfDashboardData<BillingContext>>();
    }

    [Fact]
    public async Task The_cache_uses_the_app_distributed_cache_when_it_has_one()
    {
        await AddAsync("org-1");
        var distributed = new CountingCache();
        await using var app = await StartAsync(cache: true, services => services.AddSingleton<IDistributedCache>(distributed));

        await ActiveAsync(app.GetTestClient(), "api/overview");

        // The cache may write to the distributed cache after it has answered.
        for (var i = 0; i < 50 && distributed.Keys.IsEmpty; i++)
        {
            await Task.Delay(100, Ct);
        }

        distributed.Keys.Should().Contain(k => k.StartsWith("masonlab-subscriptions-dashboard:overview", StringComparison.Ordinal));
    }

    [Fact]
    public void A_cache_time_of_zero_or_less_is_refused()
    {
        var builder = new ServiceCollection().AddSubscriptionsDashboard();

        var act = () => builder.CacheCounts(TimeSpan.Zero);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void The_cache_time_defaults_to_a_minute_and_the_last_call_wins()
    {
        var services = new ServiceCollection();
        services.AddSubscriptionsDashboard().CacheCounts().CacheCounts(TimeSpan.FromSeconds(15));
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<DashboardCacheSettings>().Duration.Should().Be(TimeSpan.FromSeconds(15));
        new ServiceCollection().AddSubscriptionsDashboard().CacheCounts().Services.BuildServiceProvider()
            .GetRequiredService<DashboardCacheSettings>().Duration.Should().Be(TimeSpan.FromMinutes(1));
    }

    private async Task AddAsync(string subscriberId)
    {
        var plan = new Plan($"Team {subscriberId}");
        var price = Price.Create(plan.Id, "USD", BillingInterval.Monthly, 49m).Value!;
        var subscription = new Subscription(subscriberId, plan.Id, price.Id);
        subscription.Activate(DateTime.UtcNow.AddDays(-3), DateTime.UtcNow.AddDays(27));
        await using var context = _database.CreateDbContext();
        context.AddRange(plan, price, subscription);
        await context.SaveChangesAsync(Ct);
    }

    private static async Task<int> ActiveAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync($"/subscriptions/{path}", Ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return json.RootElement.GetProperty("states").GetProperty("Active").GetInt32();
    }

    private Task<Microsoft.AspNetCore.Builder.WebApplication> StartAsync(bool cache, Action<IServiceCollection>? services = null) =>
        DashboardHost.StartAsync(dashboard =>
        {
            dashboard.Services.AddSingleton<IDbContextFactory<BillingContext>>(_database);
            services?.Invoke(dashboard.Services);
            dashboard.ReadFrom<BillingContext>();
            if (cache)
            {
                dashboard.CacheCounts();
            }
        });

    /// <summary>Hands out contexts only after <see cref="Release"/>, so a test can end a request in the middle of its read.</summary>
    private sealed class HeldContexts(IDbContextFactory<BillingContext> inner) : IDbContextFactory<BillingContext>
    {
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _created;

        public Task Asked => _asked.Task;

        public int Created => _created;

        public void Release() => _released.SetResult();

        public BillingContext CreateDbContext() => inner.CreateDbContext();

        public async Task<BillingContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _created);
            _asked.TrySetResult();
            await _released.Task.WaitAsync(cancellationToken);
            return inner.CreateDbContext();
        }
    }

    private sealed class CountingCache : IDistributedCache
    {
        private readonly MemoryDistributedCacheStub _inner = new();

        public System.Collections.Concurrent.ConcurrentQueue<string> Keys { get; } = new();

        public byte[]? Get(string key) => _inner.Get(key);

        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => Task.FromResult(_inner.Get(key));

        public void Refresh(string key)
        {
        }

        public Task RefreshAsync(string key, CancellationToken token = default) => Task.CompletedTask;

        public void Remove(string key) => _inner.Remove(key);

        public Task RemoveAsync(string key, CancellationToken token = default)
        {
            _inner.Remove(key);
            return Task.CompletedTask;
        }

        public void Set(string key, byte[] value, DistributedCacheEntryOptions options)
        {
            Keys.Enqueue(key);
            _inner.Set(key, value);
        }

        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
        {
            Set(key, value, options);
            return Task.CompletedTask;
        }
    }

    private sealed class MemoryDistributedCacheStub
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> _values = new(StringComparer.Ordinal);

        public byte[]? Get(string key) => _values.TryGetValue(key, out var value) ? value : null;

        public void Set(string key, byte[] value) => _values[key] = value;

        public void Remove(string key) => _values.TryRemove(key, out _);
    }
}
