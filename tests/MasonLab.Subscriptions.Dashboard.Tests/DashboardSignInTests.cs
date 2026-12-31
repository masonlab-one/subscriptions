using System.Net;
using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MasonLab.Subscriptions.Dashboard.Tests;

/// <summary>
/// An app that is only an API, whose own sign-in is not the browser's, gives the dashboard a cookie sign-in of its own
/// through a policy that names that scheme. Pages follow the cookie's redirects; the dashboard's reads answer 401 and 403.
/// </summary>
public sealed class DashboardSignInTests
{
    private const string Scheme = "Dashboard";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Signed_out_the_page_goes_to_the_sign_in_address_and_reads_answer_401()
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient();

        var page = await client.GetAsync("/subscriptions/", Ct);
        var file = await client.GetAsync("/subscriptions/main-ABC.js", Ct);
        var read = await client.GetAsync("/subscriptions/api/pages", Ct);
        page.StatusCode.Should().Be(HttpStatusCode.Redirect);
        page.Headers.Location!.ToString().Should().StartWith("http://localhost/dashboard-sign-in?ReturnUrl=%2Fsubscriptions%2F");
        file.StatusCode.Should().Be(HttpStatusCode.Redirect);
        read.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Signed_in_staff_read_the_page_and_its_api()
    {
        await using var app = await StartAsync();
        var client = await SignedInAsync(app, "staff");

        var page = await client.GetAsync("/subscriptions/", Ct);
        var read = await client.GetAsync("/subscriptions/api/pages", Ct);

        page.StatusCode.Should().Be(HttpStatusCode.OK);
        read.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Signed_in_without_the_staff_role_the_page_goes_to_access_denied_and_reads_answer_403()
    {
        await using var app = await StartAsync();
        var client = await SignedInAsync(app, "viewer");

        var page = await client.GetAsync("/subscriptions/", Ct);
        var read = await client.GetAsync("/subscriptions/api/pages", Ct);

        page.StatusCode.Should().Be(HttpStatusCode.Redirect);
        page.Headers.Location!.AbsolutePath.Should().Be("/dashboard-no-access");
        read.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_api_scheme_of_the_app_does_not_open_the_dashboard()
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Api-User", "staff");

        var api = await client.GetAsync("/me", Ct);
        var read = await client.GetAsync("/subscriptions/api/pages", Ct);

        api.StatusCode.Should().Be(HttpStatusCode.OK);
        read.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("/dashboard-sign-in", null, "content=\"/dashboard-sign-in\"")]
    [InlineData("/dashboard-sign-in", "/billing", "content=\"/billing/dashboard-sign-in\"")]
    [InlineData("https://id.example.com/sign-in", null, "content=\"https://id.example.com/sign-in\"")]
    public async Task The_shell_carries_the_sign_in_address_with_the_app_path_base(string path, string? pathBase, string meta)
    {
        await using var app = await DashboardHost.StartAsync(options: o => o.SignInPath = path, pathBase: pathBase);

        var html = await app.GetTestClient().GetStringAsync($"{pathBase}/subscriptions/", Ct);

        html.Should().Contain($"<meta name=\"masonlab-dashboard-sign-in\" {meta}>");
    }

    [Fact]
    public async Task Without_a_sign_in_address_the_shell_has_none()
    {
        await using var app = await DashboardHost.StartAsync();

        var html = await app.GetTestClient().GetStringAsync("/subscriptions/", Ct);

        html.Should().NotContain("masonlab-dashboard-sign-in");
    }

    [Fact]
    public async Task Authorization_without_a_policy_or_role_is_warned_about_once_when_the_app_starts()
    {
        var logs = new ListLogger();
        await using var app = await DashboardHost.StartAsync(
            pages: d => d.Services.AddSingleton<ILoggerProvider>(logs),
            endpoints: g => g.RequireAuthorization(),
            environment: "Production");

        logs.Messages.Where(m => m.Contains("without naming a policy or role", StringComparison.Ordinal)).Should().ContainSingle();
    }

    [Theory]
    [InlineData("Everyone", null)]
    [InlineData(null, "staff")]
    public async Task Authorization_that_names_a_policy_or_a_role_is_not_warned_about(string? policy, string? roles)
    {
        var logs = new ListLogger();
        await using var app = await DashboardHost.StartAsync(
            pages: d => d.Services.AddSingleton<ILoggerProvider>(logs),
            endpoints: g => g.RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute { Policy = policy, Roles = roles }),
            environment: "Production");

        logs.Messages.Should().NotContain(m => m.Contains("without naming a policy or role", StringComparison.Ordinal));
    }

    private static async Task<HttpClient> SignedInAsync(WebApplication app, string user)
    {
        var client = app.GetTestClient();
        var response = await client.PostAsync($"/test-sign-in?user={user}", null, Ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var cookie = response.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        client.DefaultRequestHeaders.Add("Cookie", cookie);
        return client;
    }

    // The API's own scheme stays the default; the dashboard's cookie is only named by its policy.
    private static async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication("Api")
            .AddScheme<AuthenticationSchemeOptions, ApiHeaderHandler>("Api", null)
            .AddCookie(Scheme, o =>
            {
                o.LoginPath = "/dashboard-sign-in";
                o.AccessDeniedPath = "/dashboard-no-access";
            });
        builder.Services.AddAuthorization(o => o.AddPolicy("SubscriptionsStaff", p => p
            .AddAuthenticationSchemes(Scheme)
            .RequireAuthenticatedUser()
            .RequireRole("billing-staff")));
        builder.Services.AddSubscriptionsDashboard(o => o.SignInPath = "/dashboard-sign-in");
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/me", (ClaimsPrincipal user) => user.Identity!.Name).RequireAuthorization();
        app.MapPost("/test-sign-in", async (HttpContext context, string user) =>
        {
            var claims = new List<Claim> { new(ClaimTypes.Name, user) };
            if (user == "staff")
            {
                claims.Add(new Claim(ClaimTypes.Role, "billing-staff"));
            }

            await context.SignInAsync(Scheme, new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme)));
        });
        app.MapSubscriptionsDashboard().RequireAuthorization("SubscriptionsStaff");
        await app.StartAsync(Ct);
        return app;
    }

    private sealed class ApiHeaderHandler(
        Microsoft.Extensions.Options.IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        System.Text.Encodings.Web.UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(Request.Headers["X-Api-User"] is [{ } user]
                ? AuthenticateResult.Success(new AuthenticationTicket(
                    new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, user), new Claim(ClaimTypes.Role, "billing-staff")], "Api")), "Api"))
                : AuthenticateResult.NoResult());
    }

    private sealed class ListLogger : ILoggerProvider, ILogger
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Enqueue(formatter(state, exception));

        public void Dispose()
        {
        }
    }
}
