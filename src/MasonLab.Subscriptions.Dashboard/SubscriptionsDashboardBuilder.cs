using MasonLab.Subscriptions.Dashboard.Data;
using MasonLab.Subscriptions.Dashboard.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MasonLab.Subscriptions.Dashboard;

/// <summary>Adds pages to the dashboard.</summary>
public sealed class SubscriptionsDashboardBuilder
{
    internal SubscriptionsDashboardBuilder(IServiceCollection services) => Services = services;

    /// <summary>The app's services.</summary>
    public IServiceCollection Services { get; }

    /// <summary>
    /// Reads the dashboard's figures from <typeparamref name="TContext"/>, the app's context that maps the subscription
    /// tables (<c>ApplySubscriptionModel</c>). It needs <c>AddDbContextFactory&lt;TContext&gt;</c>. Without this call the
    /// dashboard shows only the pages that other packages add.
    /// </summary>
    /// <typeparam name="TContext">The app's context.</typeparam>
    /// <returns>This builder.</returns>
    public SubscriptionsDashboardBuilder ReadFrom<TContext>()
        where TContext : DbContext
    {
        Services.TryAddSingleton(TimeProvider.System);
        Services.TryAddScoped<DashboardRequest>();
        Services.TryAddScoped<EfDashboardData<TContext>>();
        Services.TryAddScoped<IDashboardData>(services =>
        {
            var live = Live(services);
            return services.GetService<DashboardCacheSettings>() is { } settings
                ? new CachedDashboardData(
                    live,
                    services.GetRequiredService<IServiceScopeFactory>(),
                    Live,
                    services.GetRequiredService<HybridCache>(),
                    settings,
                    services.GetRequiredService<DashboardRequest>(),
                    services.GetRequiredService<TimeProvider>())
                : live;
        });
        return this;

        static IDashboardData Live(IServiceProvider services) => services.GetRequiredService<EfDashboardData<TContext>>();
    }

    /// <summary>
    /// Keeps the overview's numbers and the lists' tab counts in the app's <see cref="HybridCache"/> for
    /// <paramref name="duration"/> (60 seconds when not given), so busy dashboards don't count every table on every
    /// read. The cache is in memory, and also in the app's distributed cache (such as Redis) when the app registers one.
    /// Rows, searches and detail pages are always read live, and the Refresh button reads the numbers again.
    /// </summary>
    /// <param name="duration">How long the numbers stay cached; more than zero.</param>
    /// <returns>This builder.</returns>
    public SubscriptionsDashboardBuilder CacheCounts(TimeSpan? duration = null)
    {
        if (duration is { } given && given <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), given, "The cache duration must be more than zero.");
        }

        var length = duration ?? TimeSpan.FromSeconds(60);
        Services.RemoveAll<DashboardCacheSettings>();
        Services.AddSingleton(new DashboardCacheSettings(length));
        Services.AddHybridCache();
        Services.TryAddSingleton<IHybridCacheSerializer<Overview>>(
            new JsonCacheSerializer<Overview>(DashboardJsonContext.Default.Overview));
        Services.TryAddSingleton<IHybridCacheSerializer<CachedCounts>>(
            new JsonCacheSerializer<CachedCounts>(DashboardJsonContext.Default.CachedCounts));
        return this;
    }

    /// <summary>Adds a page. Its id must be unique; a second page with the same id stops the app from starting.</summary>
    /// <param name="page">The page.</param>
    /// <returns>This builder.</returns>
    public SubscriptionsDashboardBuilder AddPage(DashboardPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        DashboardPageRules.Check(page);
        Services.Configure<SubscriptionsDashboardOptions>(options => options.Pages.Add(page));
        return this;
    }
}
