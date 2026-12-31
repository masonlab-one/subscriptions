using System.Net;
using System.Text.Json;
using AwesomeAssertions;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Tests;
using MasonLab.Subscriptions.SharedKernel.Enums;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasonLab.Subscriptions.Dashboard.Tests;

/// <summary>The read endpoints answer only when the app said where to read from, and never let a browser keep them.</summary>
public sealed class DashboardDataEndpointTests : IAsyncDisposable
{
    private readonly SqliteDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return _database.DisposeAsync();
    }

    [Theory]
    [InlineData("api/overview")]
    [InlineData("api/subscribers")]
    [InlineData("api/invoices")]
    [InlineData("api/payments")]
    [InlineData("api/providers")]
    [InlineData("api/webhooks")]
    public async Task Without_ReadFrom_every_read_answers_404(string path)
    {
        await using var app = await DashboardHost.StartAsync();

        var response = await app.GetTestClient().GetAsync($"/subscriptions/{path}", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("api/overview")]
    [InlineData("api/subscribers?tab=PastDue&provider=Polar&q=acme&page=2")]
    [InlineData("api/invoices?tab=Overdue")]
    [InlineData("api/payments?tab=Disputed")]
    [InlineData("api/providers")]
    [InlineData("api/webhooks?tab=All")]
    public async Task With_ReadFrom_each_read_answers_json_that_is_not_stored(string path)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync($"/subscriptions/{path}", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
    }

    [Fact]
    public async Task Times_are_written_as_utc_with_their_z()
    {
        await using var app = await StartAsync();

        using var json = JsonDocument.Parse(await app.GetTestClient().GetStringAsync("/subscriptions/api/overview", Ct));

        json.RootElement.GetProperty("asOf").GetString().Should().EndWith("Z");
    }

    [Theory]
    [InlineData("api/subscribers/6f9d1c2e-8a43-4d6b-9a3e-0c2f5b7d1e40")]
    [InlineData("api/webhooks/6f9d1c2e-8a43-4d6b-9a3e-0c2f5b7d1e40")]
    [InlineData("api/subscribers/not-a-guid")]
    [InlineData("api/nothing-here")]
    public async Task An_unknown_id_or_address_answers_404(string path)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync($"/subscriptions/{path}", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Names_come_from_an_ISubscriberNames_the_app_registers_per_request()
    {
        var plan = new Plan("Team");
        var price = Price.Create(plan.Id, "USD", BillingInterval.Monthly, 49m).Value!;
        var subscription = new Subscription("org-7", plan.Id, price.Id);
        subscription.Activate(DateTime.UtcNow.AddDays(-3), DateTime.UtcNow.AddDays(27));
        await using (var context = _database.CreateDbContext())
        {
            context.AddRange(plan, price, subscription);
            await context.SaveChangesAsync(Ct);
        }

        await using var app = await StartAsync(services => services.AddScoped<ISubscriberNames, Names>());

        var text = await app.GetTestClient().GetStringAsync("/subscriptions/api/subscribers?q=north", Ct);

        using var json = JsonDocument.Parse(text);
        var row = json.RootElement.GetProperty("items").EnumerateArray().Single();
        row.GetProperty("subscriberId").GetString().Should().Be("org-7");
        row.GetProperty("name").GetString().Should().Be("Northwind Traders");
    }

    private Task<Microsoft.AspNetCore.Builder.WebApplication> StartAsync(Action<IServiceCollection>? services = null) =>
        DashboardHost.StartAsync(dashboard =>
        {
            dashboard.Services.AddSingleton<IDbContextFactory<BillingContext>>(_database);
            services?.Invoke(dashboard.Services);
            dashboard.ReadFrom<BillingContext>();
        });

    private sealed class Names : ISubscriberNames
    {
        public Task<IReadOnlyDictionary<string, string>> NamesAsync(IReadOnlyCollection<string> subscriberIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(subscriberIds.ToDictionary(id => id, _ => "Northwind Traders"));

        public Task<IReadOnlyCollection<string>> SearchAsync(string text, int limit, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyCollection<string>>(["org-7"]);
    }
}
