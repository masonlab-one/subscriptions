using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace MasonLab.Subscriptions.Dashboard.Tests;

public sealed class DashboardEndpointTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Page_list_names_each_added_page_with_its_script_under_the_dashboard()
    {
        await using var app = await DashboardHost.StartAsync(d => d
            .AddPage(new DashboardPage("second", "Second", "test-second", "page.js", DashboardHost.PageFiles()) { Order = 2 })
            .AddPage(new DashboardPage("first", "First", "test-first", "page.js", DashboardHost.PageFiles()) { Order = 1, Group = "Tools" }));
        var client = app.GetTestClient();

        var pages = await client.GetFromJsonAsync<PageEntry[]>("/subscriptions/api/pages", Cancel);

        pages.Should().BeEquivalentTo(
            [
                new PageEntry("first", "First", "Tools", 1, "test-first", "pages/first/page.js"),
                new PageEntry("second", "Second", null, 2, "test-second", "pages/second/page.js"),
            ],
            o => o.WithStrictOrdering());
    }

    [Fact]
    public async Task Page_files_are_served_from_the_page_own_provider()
    {
        await using var app = await DashboardHost.StartAsync(d =>
            d.AddPage(new DashboardPage("tools", "Tools", "test-page", "page.js", DashboardHost.PageFiles())));
        var client = app.GetTestClient();

        var response = await client.GetAsync("/subscriptions/pages/tools/page.js", Cancel);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/javascript");
        (await response.Content.ReadAsStringAsync(Cancel)).Should().Contain("customElements.define('test-page'");
        (await client.GetAsync("/subscriptions/pages/tools/missing.js", Cancel)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync("/subscriptions/pages/other/page.js", Cancel)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("/subscriptions")]
    [InlineData("/subscriptions/")]
    [InlineData("/subscriptions/p/tools")]
    public async Task Shell_routes_answer_with_the_index_and_its_base_address(string path)
    {
        await using var app = await DashboardHost.StartAsync();
        var client = app.GetTestClient();

        var response = await client.GetAsync(path, Cancel);
        var html = await response.Content.ReadAsStringAsync(Cancel);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoCache.Should().BeTrue();
        html.Should().Contain("<base href=\"/subscriptions/\">").And.Contain("<sd-root>");
    }

    [Fact]
    public async Task Base_address_includes_the_app_path_base_and_a_custom_prefix()
    {
        await using var app = await DashboardHost.StartAsync(prefix: "/admin/billing", pathBase: "/app");
        var client = app.GetTestClient();

        var html = await client.GetStringAsync("/app/admin/billing/p/x", Cancel);

        html.Should().Contain("<base href=\"/app/admin/billing/\">");
    }

    [Fact]
    public async Task Shell_files_are_embedded_and_cached_for_good()
    {
        await using var app = await DashboardHost.StartAsync();
        var client = app.GetTestClient();
        var html = await client.GetStringAsync("/subscriptions/", Cancel);
        var script = System.Text.RegularExpressions.Regex.Match(html, "src=\"(main-[^\"]+\\.js)\"").Groups[1].Value;

        var response = await client.GetAsync($"/subscriptions/{script}", Cancel);

        script.Should().NotBeEmpty();
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl!.ToString().Should().Contain("immutable");
        (await client.GetAsync("/subscriptions/missing.js", Cancel)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task In_development_without_authorization_only_this_machine_gets_an_answer()
    {
        await using var app = await DashboardHost.StartAsync();

        (await app.GetTestClient().GetAsync("/subscriptions/api/pages", Cancel)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Remote(app).GetAsync("/subscriptions/api/pages", Cancel)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Outside_development_without_authorization_nobody_gets_an_answer_not_even_this_machine()
    {
        await using var app = await DashboardHost.StartAsync(environment: "Production");

        (await app.GetTestClient().GetAsync("/subscriptions/", Cancel)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await app.GetTestClient().GetAsync("/subscriptions/api/pages", Cancel)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task With_authorization_on_the_endpoints_other_machines_get_an_answer()
    {
        await using var app = await DashboardHost.StartAsync(
            environment: "Production", endpoints: g => g.RequireAuthorization("Everyone"));

        (await Remote(app).GetAsync("/subscriptions/api/pages", Cancel)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Authorization_lifted_again_with_allow_anonymous_does_not_count()
    {
        await using var app = await DashboardHost.StartAsync(
            environment: "Production", endpoints: g => g.RequireAuthorization("Everyone").AllowAnonymous());

        (await app.GetTestClient().GetAsync("/subscriptions/api/pages", Cancel)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Local_requests_only_answers_this_machine_in_any_environment_even_with_authorization()
    {
        await using var app = await DashboardHost.StartAsync(
            options: o => o.Access = DashboardAccess.LocalRequestsOnly,
            environment: "Production",
            endpoints: g => g.RequireAuthorization("Everyone"));

        (await app.GetTestClient().GetAsync("/subscriptions/api/pages", Cancel)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Remote(app).GetAsync("/subscriptions/api/pages", Cancel)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Open_answers_every_request_that_reaches_the_endpoints()
    {
        await using var app = await DashboardHost.StartAsync(options: o => o.Access = DashboardAccess.Open, environment: "Production");

        (await Remote(app).GetAsync("/subscriptions/api/pages", Cancel)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("X-Forwarded-For", "203.0.113.7")]
    [InlineData("Forwarded", "for=203.0.113.7")]
    [InlineData("X-Original-For", "203.0.113.7:443")]
    [InlineData("X-Real-IP", "203.0.113.7")]
    public async Task Requests_a_proxy_on_this_machine_passed_on_are_not_local(string header, string value)
    {
        await using var app = await DashboardHost.StartAsync(options: o => o.Access = DashboardAccess.LocalRequestsOnly);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/subscriptions/api/pages");
        request.Headers.TryAddWithoutValidation(header, value);

        var response = await app.GetTestClient().SendAsync(request, Cancel);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public void A_request_without_a_remote_address_is_not_local()
    {
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();

        DashboardAccessFilter.IsLocal(context).Should().BeFalse();

        context.Connection.RemoteIpAddress = IPAddress.IPv6Loopback;
        DashboardAccessFilter.IsLocal(context).Should().BeTrue();
    }

    [Fact]
    public async Task Two_pages_with_one_id_are_refused_when_the_dashboard_starts()
    {
        var start = () => DashboardHost.StartAsync(d => d
            .AddPage(new DashboardPage("tools", "One", "test-one", "page.js", DashboardHost.PageFiles()))
            .AddPage(new DashboardPage("tools", "Two", "test-two", "page.js", DashboardHost.PageFiles())));

        await start.Should().ThrowAsync<Microsoft.Extensions.Options.OptionsValidationException>()
            .WithMessage("*same id*");
    }

    private static HttpClient Remote(WebApplication app)
    {
        var server = app.GetTestServer();
        return new HttpClient(new RemoteHandler(server)) { BaseAddress = server.BaseAddress };
    }

    private sealed record PageEntry(string Id, string Title, string? Group, int Order, string Element, string Script);

    /// <summary>Sends requests as if from another machine.</summary>
    private sealed class RemoteHandler(TestServer server) : DelegatingHandler(server.CreateHandler(c =>
        c.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.7")));
}
