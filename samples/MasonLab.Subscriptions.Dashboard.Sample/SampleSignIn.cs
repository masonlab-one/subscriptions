using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// The sample run as an app that is only an API (<c>--Sample:SignIn=true</c>): the API's own sign-in is not one a browser
/// can use, so the dashboard gets a cookie sign-in of its own, which only its policy names. The two made-up accounts
/// stand in for however your app checks its staff; an identity provider (OpenID Connect) is the better fit there.
/// </summary>
internal static class SampleSignIn
{
    public const string Scheme = "Dashboard";
    public const string Policy = "SubscriptionsStaff";
    public const string Path = "/dashboard-sign-in";
    private const string NoAccessPath = "/dashboard-no-access";
    private const string StaffRole = "billing-staff";

    // Made-up accounts for the sample only: "staff" may read the dashboard, "viewer" may not.
    private static readonly Dictionary<string, bool> Accounts = new(StringComparer.Ordinal) { ["staff"] = true, ["viewer"] = false };

    public static void Add(IServiceCollection services)
    {
        services.AddAuthentication()
            .AddCookie(Scheme, o =>
            {
                o.Cookie.Name = "sample-dashboard";
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest; // Always, once the app runs on https
                o.LoginPath = Path;
                o.AccessDeniedPath = NoAccessPath;
                o.ExpireTimeSpan = TimeSpan.FromHours(8);
                o.SlidingExpiration = true;
            });
        services.AddAuthorization(o => o.AddPolicy(Policy, p => p
            .AddAuthenticationSchemes(Scheme)
            .RequireAuthenticatedUser()
            .RequireRole(StaffRole)));
        services.AddAntiforgery();
    }

    public static void Map(WebApplication app)
    {
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAntiforgery();

        app.MapGet(Path, (HttpContext context, IAntiforgery antiforgery, string? returnUrl, bool? failed) =>
            Page("Sign in to the dashboard", Form(context, antiforgery, returnUrl, failed == true)));

        app.MapPost(Path, async (HttpContext context, [FromForm] string user, [FromForm] string password, [FromForm] string? returnUrl) =>
        {
            if (!Accounts.TryGetValue(user, out var staff) || password != "sample")
            {
                return Results.Redirect($"{Path}?failed=true&returnUrl={Uri.EscapeDataString(returnUrl ?? string.Empty)}");
            }

            var claims = new List<Claim> { new(ClaimTypes.Name, user) };
            if (staff)
            {
                claims.Add(new Claim(ClaimTypes.Role, StaffRole));
            }

            await context.SignInAsync(Scheme, new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme)));
            return Results.LocalRedirect(IsLocal(returnUrl) ? returnUrl! : "/subscriptions/");
        });

        app.MapGet(NoAccessPath, (HttpContext context, IAntiforgery antiforgery, string? returnUrl) =>
            Page("No access", $"""
                <p>This account may not read the subscriptions dashboard.</p>
                <p>Sign in with another account:</p>
                {Form(context, antiforgery, returnUrl, failed: false)}
                """));
    }

    private static bool IsLocal(string? url) =>
        !string.IsNullOrEmpty(url) && url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal) && !url.StartsWith("/\\", StringComparison.Ordinal);

    private static string Form(HttpContext context, IAntiforgery antiforgery, string? returnUrl, bool failed)
    {
        var tokens = antiforgery.GetAndStoreTokens(context);
        var error = failed ? "<p role=\"alert\">That account and password don't match.</p>" : string.Empty;
        return $"""
            {error}
            <form method="post" action="{Path}">
              <input type="hidden" name="{tokens.FormFieldName}" value="{WebUtility.HtmlEncode(tokens.RequestToken)}">
              <input type="hidden" name="returnUrl" value="{WebUtility.HtmlEncode(returnUrl)}">
              <label>Account <input name="user" autocomplete="username" required></label>
              <label>Password <input name="password" type="password" autocomplete="current-password" required></label>
              <button type="submit">Sign in</button>
            </form>
            <p class="hint">Sample accounts: <code>staff</code> (may read the dashboard) and <code>viewer</code> (may not), password <code>sample</code>.</p>
            """;
    }

    private static IResult Page(string title, string body) => Results.Content($$"""
        <!doctype html>
        <html lang="en">
        <head>
          <meta charset="utf-8">
          <meta name="viewport" content="width=device-width, initial-scale=1">
          <title>{{title}}</title>
          <style>
            body { font: 15px/1.5 system-ui, sans-serif; max-width: 22rem; margin: 4rem auto; padding: 0 1rem; color: #1f2328; }
            label { display: block; margin-top: .75rem; }
            input:not([type=hidden]) { display: block; width: 100%; box-sizing: border-box; padding: .45rem; margin-top: .25rem; }
            button { margin-top: 1rem; padding: .5rem 1rem; }
            .hint { color: #59636e; font-size: 13px; margin-top: 1.5rem; }
          </style>
        </head>
        <body>
          <h1>{{title}}</h1>
          {{body}}
        </body>
        </html>
        """, "text/html; charset=utf-8");
}
