using MasonLab.Subscriptions.Dashboard;

// The usual home of service registration, so apps find it without another using.
#pragma warning disable IDE0130
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130

/// <summary>Registers the subscriptions dashboard.</summary>
public static class SubscriptionsDashboardServiceCollectionExtensions
{
    /// <summary>Adds the dashboard's services. Map it with <c>MapSubscriptionsDashboard</c>.</summary>
    /// <param name="services">The app's services.</param>
    /// <param name="configure">Changes the options; optional.</param>
    /// <returns>A builder that adds pages.</returns>
    public static SubscriptionsDashboardBuilder AddSubscriptionsDashboard(
        this IServiceCollection services, Action<SubscriptionsDashboardOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var options = services.AddOptions<SubscriptionsDashboardOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        options
            .Validate(o => DashboardPageRules.HaveUniqueIds(o.Pages), "Two dashboard pages use the same id.")
            .ValidateOnStart();
        services.AddSingleton<DashboardShell>();
        services.AddHostedService<DashboardAuthorizationCheck>();
        return new SubscriptionsDashboardBuilder(services);
    }
}
