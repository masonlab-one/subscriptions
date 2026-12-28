using MasonLab.Subscriptions.Dashboard;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

// A package adds its page the same way: a custom element in a script that it embeds.
// The sample runs on your own machine only. A real app puts its authorization on MapSubscriptionsDashboard instead.
builder.Services.AddSubscriptionsDashboard(o => o.Access = DashboardAccess.LocalRequestsOnly)
    .AddPage(new DashboardPage(
        Id: "sample",
        Title: "Sample page",
        Element: "sample-dashboard-page",
        Script: "sample-page.js",
        Assets: new ManifestEmbeddedFileProvider(typeof(Program).Assembly, "SamplePage")));

var app = builder.Build();
app.MapSubscriptionsDashboard("/subscriptions");
app.MapGet("/", () => Results.Redirect("/subscriptions/"));
await app.RunAsync();
