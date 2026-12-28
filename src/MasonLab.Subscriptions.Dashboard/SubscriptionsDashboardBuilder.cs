using Microsoft.Extensions.DependencyInjection;

namespace MasonLab.Subscriptions.Dashboard;

/// <summary>Adds pages to the dashboard.</summary>
public sealed class SubscriptionsDashboardBuilder
{
    internal SubscriptionsDashboardBuilder(IServiceCollection services) => Services = services;

    /// <summary>The app's services.</summary>
    public IServiceCollection Services { get; }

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
