using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MasonLab.Subscriptions.Dashboard;

/// <summary>
/// Applies <see cref="SubscriptionsDashboardOptions.Access"/>: answers 404 to a request the dashboard may not answer.
/// A request that a proxy passed on carries forwarding headers, and one over a Unix socket or named pipe has no remote
/// address: neither counts as local, since a proxy on the same machine makes outside requests look like they come from
/// there. A proxy that adds no header still does, which is why the default outside Development needs authorization.
/// </summary>
internal sealed partial class DashboardAccessFilter(
    IOptions<SubscriptionsDashboardOptions> options,
    IHostEnvironment environment,
    ILogger<DashboardAccessFilter> logger) : IEndpointFilter
{
    private static readonly string[] ForwardingHeaders =
        ["Forwarded", "X-Forwarded-For", "X-Forwarded-Host", "X-Original-For", "X-Real-IP", "X-Client-IP"];

    private int warned;


    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var allowed = options.Value.Access switch
        {
            DashboardAccess.Open => true,
            DashboardAccess.LocalRequestsOnly => IsLocal(http),
            _ when RequiresAuthorization(http) => true,
            _ when environment.IsDevelopment() => IsLocal(http),
            _ => Refuse(),
        };

        return allowed ? next(context) : ValueTask.FromResult<object?>(Results.NotFound());
    }

    internal static bool IsLocal(HttpContext context)
    {
        if (ForwardingHeaders.Any(context.Request.Headers.ContainsKey))
        {
            return false;
        }

        var connection = context.Connection;
        return connection.RemoteIpAddress is { } remote
            && (IPAddress.IsLoopback(remote) || remote.Equals(connection.LocalIpAddress));
    }

    // Authorization the app put on the endpoints, and did not lift again with AllowAnonymous.
    private static bool RequiresAuthorization(HttpContext context)
    {
        var metadata = context.GetEndpoint()?.Metadata;
        return metadata is not null
            && metadata.GetMetadata<IAuthorizeData>() is not null
            && metadata.GetMetadata<IAllowAnonymous>() is null;
    }

    private bool Refuse()
    {
        if (Interlocked.Exchange(ref warned, 1) == 0)
        {
            LogRefused(logger, environment.EnvironmentName);
        }

        return false;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message =
        "The subscriptions dashboard answers 404 in the {Environment} environment: its endpoints require no authorization. " +
        "Add it with MapSubscriptionsDashboard().RequireAuthorization(...), or set SubscriptionsDashboardOptions.Access.")]
    private static partial void LogRefused(ILogger logger, string environment);
}
