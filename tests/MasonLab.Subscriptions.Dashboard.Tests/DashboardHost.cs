using MasonLab.Subscriptions.Dashboard;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

namespace MasonLab.Subscriptions.Dashboard.Tests;

/// <summary>An in-memory app with the dashboard mapped and a page added the way a package adds one.</summary>
internal static class DashboardHost
{
    public static IFileProvider PageFiles() => new InMemoryFiles(new Dictionary<string, string>
    {
        ["page.js"] = "customElements.define('test-page', class extends HTMLElement {});",
    });

    public static async Task<WebApplication> StartAsync(
        Action<SubscriptionsDashboardBuilder>? pages = null,
        Action<SubscriptionsDashboardOptions>? options = null,
        string prefix = "/subscriptions",
        string? pathBase = null,
        string environment = "Development",
        Action<RouteGroupBuilder>? endpoints = null)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Services.AddAuthorization(o => o.AddPolicy("Everyone", p => p.RequireAssertion(_ => true)));
        builder.WebHost.UseTestServer();
        var dashboard = builder.Services.AddSubscriptionsDashboard(options);
        pages?.Invoke(dashboard);
        var app = builder.Build();
        // The test server sets no remote address; give requests the loopback one a browser on this machine would have.
        app.Use((context, next) =>
        {
            context.Connection.RemoteIpAddress ??= System.Net.IPAddress.Loopback;
            return next(context);
        });
        if (pathBase is not null)
        {
            app.UsePathBase(pathBase);
        }

        app.UseRouting();
        app.UseAuthorization();
        var group = app.MapSubscriptionsDashboard(prefix);
        endpoints?.Invoke(group);
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }
}
