using MasonLab.Subscriptions.Dashboard.Data;
using MasonLab.Subscriptions.Dashboard.Data.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace MasonLab.Subscriptions.Dashboard;

/// <summary>The read-only data endpoints under <c>api/</c>. They answer 404 until the app calls <c>ReadFrom</c>.</summary>
internal static class DashboardDataEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        // A signed-out read answers 401 (or 403) rather than a redirect to the app's sign-in page, so the dashboard can
        // say so; the page itself still follows the app's redirect.
        var api = group.MapGroup("/api").DisableCookieRedirect();

        api.MapGet("/overview", async (HttpContext http, CancellationToken ct) =>
            await With(http, async data => Json(await data.OverviewAsync(ct), DashboardJsonContext.Default.Overview)));

        api.MapGet("/subscribers", async (HttpContext http, string? tab, string? provider, string? q, int? page, CancellationToken ct) =>
            await With(http, async data => Json(
                await data.SubscribersAsync(Query(tab, provider, q, page), ct), DashboardJsonContext.Default.ListPageSubscriberRow)));

        api.MapGet("/subscribers/{id:guid}", async (HttpContext http, Guid id, CancellationToken ct) =>
            await With(http, async data => await data.SubscriberAsync(id, ct) is { } detail
                ? Json(detail, DashboardJsonContext.Default.SubscriberDetail)
                : Results.NotFound()));

        api.MapGet("/invoices", async (HttpContext http, string? tab, string? provider, string? q, int? page, CancellationToken ct) =>
            await With(http, async data => Json(
                await data.InvoicesAsync(Query(tab, provider, q, page), ct), DashboardJsonContext.Default.ListPageInvoiceRow)));

        api.MapGet("/payments", async (HttpContext http, string? tab, string? provider, string? q, int? page, CancellationToken ct) =>
            await With(http, async data => Json(
                await data.PaymentsAsync(Query(tab, provider, q, page), ct), DashboardJsonContext.Default.ListPagePaymentRow)));

        api.MapGet("/providers", async (HttpContext http, CancellationToken ct) =>
            await With(http, async data => Json(await data.ProvidersAsync(ct), DashboardJsonContext.Default.IReadOnlyListProviderView)));

        api.MapGet("/webhooks", async (HttpContext http, string? tab, string? provider, string? q, int? page, CancellationToken ct) =>
            await With(http, async data => Json(
                await data.WebhooksAsync(Query(tab, provider, q, page), ct), DashboardJsonContext.Default.WebhookPage)));

        api.MapGet("/webhooks/{id:guid}", async (HttpContext http, Guid id, CancellationToken ct) =>
            await With(http, async data => await data.WebhookAsync(id, ct) is { } detail
                ? Json(detail, DashboardJsonContext.Default.WebhookDetail)
                : Results.NotFound()));
    }

    private static ListQuery Query(string? tab, string? provider, string? q, int? page) =>
        new(string.IsNullOrWhiteSpace(tab) ? null : tab, string.IsNullOrWhiteSpace(provider) ? null : provider, q, page is > 0 ? page.Value : 1);

    private static async Task<IResult> With(HttpContext http, Func<IDashboardData, Task<IResult>> read)
    {
        if (http.RequestServices.GetService(typeof(IDashboardData)) is not IDashboardData data)
        {
            return Results.NotFound();
        }

        if (http.RequestServices.GetService(typeof(DashboardRequest)) is DashboardRequest request)
        {
            request.Fresh = http.Request.Query.ContainsKey("fresh");
        }

        http.Response.Headers.CacheControl = "no-store";
        return await read(data).ConfigureAwait(false);
    }

    private static IResult Json<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) => Results.Json(value, type);
}
