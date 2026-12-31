using MasonLab.Subscriptions.Dashboard;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;

// The usual home of endpoint mapping, so apps find it without another using.
#pragma warning disable IDE0130
namespace Microsoft.AspNetCore.Builder;
#pragma warning restore IDE0130

/// <summary>Maps the subscriptions dashboard.</summary>
public static class SubscriptionsDashboardEndpointRouteBuilderExtensions
{
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    /// <summary>
    /// Serves the dashboard under <paramref name="prefix"/>: the shell, the page list at <c>api/pages</c> and each
    /// added page's files under <c>pages/{id}/</c>. Add your authorization to the returned group.
    /// </summary>
    /// <param name="endpoints">The app's endpoints.</param>
    /// <param name="prefix">Where the dashboard lives, for example <c>/subscriptions</c>.</param>
    /// <returns>The dashboard's endpoints, for authorization and other conventions.</returns>
    public static RouteGroupBuilder MapSubscriptionsDashboard(this IEndpointRouteBuilder endpoints, string prefix = "/subscriptions")
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        if (!prefix.StartsWith('/'))
        {
            throw new ArgumentException("The prefix must start with '/'.", nameof(prefix));
        }

        var root = prefix.TrimEnd('/');
        var group = endpoints.MapGroup(root);
        group.AddEndpointFilter<DashboardAccessFilter>();
        group.WithMetadata(new DashboardEndpointMarker(root));
        group.ExcludeFromDescription();

        group.MapGet("/api/pages", (IOptions<SubscriptionsDashboardOptions> options) =>
        {
            var pages = options.Value.Pages
                .OrderBy(p => p.Order).ThenBy(p => p.Title, StringComparer.CurrentCulture)
                .Select(p => new DashboardPageEntry(p.Id, p.Title, p.Group, p.Order, p.Element, $"pages/{p.Id}/{p.Script}"))
                .ToArray();
            return Results.Json(pages, DashboardJsonContext.Default.DashboardPageEntryArray);
        }).DisableCookieRedirect();

        DashboardDataEndpoints.Map(group);

        group.MapGet("/pages/{id}/{**path}", (string id, string? path, HttpContext context, IOptions<SubscriptionsDashboardOptions> options) =>
        {
            var page = options.Value.Pages.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.Ordinal));
            return page is null ? Results.NotFound() : File(context, page.Assets, path, "no-cache");
        });

        group.MapGet("/", (HttpContext context, DashboardShell shell, IOptions<SubscriptionsDashboardOptions> options) =>
            Index(context, shell, root, options.Value));
        group.MapGet("/{**path}", (string? path, HttpContext context, DashboardShell shell, IOptions<SubscriptionsDashboardOptions> options) =>
        {
            // The shell's own files carry a content hash in their names; any other address is a route of the shell.
            if (path is not null && path.StartsWith("api/", StringComparison.Ordinal))
            {
                return Results.NotFound();
            }

            if (!string.IsNullOrEmpty(path) && Path.HasExtension(path) && !path.Equals("index.html", StringComparison.Ordinal))
            {
                return File(context, shell.Files, path, "public, max-age=31536000, immutable");
            }

            return Index(context, shell, root, options.Value);
        });

        return group;
    }

    private static IResult Index(HttpContext context, DashboardShell shell, string root, SubscriptionsDashboardOptions options)
    {
        context.Response.Headers.CacheControl = "no-cache";
        var signIn = options.SignInPath is { Length: > 0 } path && path.StartsWith('/') && !path.StartsWith("//", StringComparison.Ordinal)
            ? $"{context.Request.PathBase}{path}"
            : options.SignInPath;
        return Results.Content(shell.Index($"{context.Request.PathBase}{root}/", signIn), "text/html; charset=utf-8");
    }

    private static IResult File(HttpContext context, IFileProvider files, string? path, string cacheControl)
    {
        if (string.IsNullOrEmpty(path) || path.Contains("..", StringComparison.Ordinal))
        {
            return Results.NotFound();
        }

        var file = files.GetFileInfo(path);
        if (!file.Exists || file.IsDirectory)
        {
            return Results.NotFound();
        }

        if (!ContentTypes.TryGetContentType(path, out var contentType))
        {
            contentType = "application/octet-stream";
        }

        context.Response.Headers.CacheControl = cacheControl;
        context.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.Stream(file.CreateReadStream(), contentType, lastModified: file.LastModified);
    }
}
