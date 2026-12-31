using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MasonLab.Subscriptions.Dashboard;

/// <summary>
/// Once the app has started, warns when the dashboard's endpoints require authorization without naming a policy or a
/// role: that only asks for a signed-in user (unless the app made its default policy stricter), so every customer of
/// the app could read every subscriber.
/// </summary>
internal sealed partial class DashboardAuthorizationCheck(
    IHostApplicationLifetime lifetime,
    IServiceProvider services,
    ILogger<DashboardAuthorizationCheck> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        lifetime.ApplicationStarted.Register(Check);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    internal static bool NamesNobody(IEnumerable<Endpoint> endpoints) =>
        endpoints
            .Where(e => e.Metadata.GetMetadata<DashboardEndpointMarker>() is not null)
            .Where(e => e.Metadata.GetMetadata<IAuthorizeData>() is not null && e.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .Any(e => e.Metadata.GetMetadata<AuthorizationPolicy>() is null
                && !e.Metadata.GetOrderedMetadata<IAuthorizeData>().Any(a => !string.IsNullOrEmpty(a.Policy) || !string.IsNullOrEmpty(a.Roles)));

    private void Check()
    {
        if (services.GetService(typeof(EndpointDataSource)) is EndpointDataSource source && NamesNobody(source.Endpoints))
        {
            LogNamesNobody(logger);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message =
        "The subscriptions dashboard requires authorization without naming a policy or role, so any signed-in user may read it " +
        "unless the app's default policy is stricter. Name a staff-only policy: MapSubscriptionsDashboard().RequireAuthorization(\"<policy>\").")]
    private static partial void LogNamesNobody(ILogger logger);
}
