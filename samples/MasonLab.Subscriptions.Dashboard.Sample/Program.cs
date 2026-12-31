using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using MasonLab.Subscriptions.Dashboard;
using MasonLab.Subscriptions.Hosting.Application.Services;
using MasonLab.Subscriptions.Infrastructure.Payments;
using MasonLab.Subscriptions.Infrastructure.Payments.Manual;
using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Results;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

// Made-up data in an in-memory SQLite database. It lives while one connection stays open; each request opens its own.
const string database = "Data Source=dashboard-sample;Mode=Memory;Cache=Shared";
using var keepAlive = new SqliteConnection(database);
keepAlive.Open();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<SampleAudit>();
builder.Services.AddDbContextFactory<SampleBilling>((services, options) => options
    .UseSqlite(database)
    .UseSubscriptions()
    .AddInterceptors(services.GetRequiredService<SampleAudit>()));

// Installed providers: never called by the dashboard, which only reads what each one can do.
builder.Services.AddPolarPayments(o => o.AccessToken = "sample");
builder.Services.AddStripePayments(o => o.SecretKey = "sample");
builder.Services.AddSingleton<IPaymentProvider, ManualPaymentProvider>();
builder.Services.AddSingleton<PaymentProviderRegistry>();
builder.Services.AddSingleton(new ProviderHealth(TimeSpan.FromMinutes(5)));
builder.Services.AddScoped<ISubscriberNames, SampleNames>();

// By default the sample answers your own machine only. With --Sample:SignIn=true it works like an app that is only an
// API: the dashboard gets a cookie sign-in of its own and a staff-only policy (see SampleSignIn).
// A package adds its page the same way as the sample page: a custom element in a script that it embeds.
var signIn = builder.Configuration.GetValue<bool>("Sample:SignIn");
if (signIn)
{
    SampleSignIn.Add(builder.Services);
}

builder.Services.AddSubscriptionsDashboard(o =>
    {
        if (signIn)
        {
            o.SignInPath = SampleSignIn.Path;
        }
        else
        {
            o.Access = DashboardAccess.LocalRequestsOnly;
        }
    })
    .ReadFrom<SampleBilling>()
    .CacheCounts(TimeSpan.FromSeconds(30))
    .AddPage(new DashboardPage(
        Id: "sample",
        Title: "Sample page",
        Element: "sample-dashboard-page",
        Script: "sample-page.js",
        Assets: new ManifestEmbeddedFileProvider(typeof(Program).Assembly, "SamplePage"))
    { Group = "Added pages" });

var app = builder.Build();

await using (var db = await app.Services.GetRequiredService<IDbContextFactory<SampleBilling>>().CreateDbContextAsync())
{
    await db.Database.EnsureCreatedAsync();
    await SampleData.SeedAsync(db, DateTime.UtcNow);
}

// Stripe refused a call a moment ago, so the providers page shows it paused.
app.Services.GetRequiredService<ProviderHealth>().Report(
    PaymentProviders.Stripe, SubscriptionError.ProviderUnavailable("Stripe answered 503."), DateTime.UtcNow);

var dashboard = app.MapSubscriptionsDashboard("/subscriptions");
if (signIn)
{
    SampleSignIn.Map(app);
    dashboard.RequireAuthorization(SampleSignIn.Policy);
}

app.MapGet("/", () => Results.Redirect("/subscriptions/"));
await app.RunAsync();
