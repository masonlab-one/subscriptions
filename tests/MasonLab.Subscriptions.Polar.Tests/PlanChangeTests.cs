using System.Net;
using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Results;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Polar.Tests;

public sealed class PlanChangeTests
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static ProviderSubscriptionChange Change(string product = "prod_2", int? seats = null, ProviderProration proration = ProviderProration.ChargeNow) =>
        new("sub_1", Polar.PriceId, product, seats, proration);

    [Fact]
    public async Task A_checkout_for_a_quantity_asks_for_that_many_seats()
    {
        var fake = new FakePolar().Answer(HttpStatusCode.OK).Answer(HttpStatusCode.Created, """{ "url": "https://polar.test/checkout/abc" }""");
        var request = new PaymentCheckoutRequest(
            Polar.SubscriberId, Polar.SubscriptionId, Polar.PriceId, "prod_1", "USD", "Acme Ltd", null, new Uri("https://app.example.com/billing"))
        {
            Quantity = 5,
        };

        await Polar.Provider(fake).CreateCheckoutAsync(request, Ct);

        fake.Requests[1].Json.GetProperty("seats").GetInt32().Should().Be(5);
    }

    [Fact]
    public async Task Seats_and_a_scheduled_change_are_read_from_the_subscription()
    {
        var json = Polar.SubscriptionJson(extra: """
             "seats": 3,
             "pending_update": { "id": "pu_1", "product_id": "prod_2", "seats": 2, "applies_at": "2027-01-01T00:00:00Z" },
            """);

        var state = PolarSubscriptionMapper.Map(Polar.Parse(json))!;

        state.Quantity.Should().Be(3);
        state.PendingChange.Should().Be(new ProviderPendingChange("prod_2", 2, AwaitingPayment: false, new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
        PolarSubscriptionMapper.Map(Polar.Parse(Polar.SubscriptionJson()))!.Should().Match<ProviderSubscriptionState>(s => s.Quantity == null && s.PendingChange == null);
    }

    [Theory]
    [InlineData(ProviderProration.ChargeNow, "invoice")]
    [InlineData(ProviderProration.NextInvoice, "prorate")]
    public async Task A_product_change_reads_the_subscription_then_patches_its_product(ProviderProration proration, string behaviour)
    {
        var fake = new FakePolar()
            .Answer(HttpStatusCode.OK, Polar.SubscriptionJson())
            .Answer(HttpStatusCode.OK, Polar.SubscriptionJson(productId: "prod_2"));

        var result = await Polar.Provider(fake).ChangeSubscriptionAsync(Change(proration: proration), Ct);

        result.Value.Should().Be(new ProviderChangeResult(ProviderChangeStatus.Applied));
        fake.Requests.Select(r => r.Method).Should().Equal(HttpMethod.Get, HttpMethod.Patch);
        var body = fake.Requests[1].Json;
        body.GetProperty("product_id").GetString().Should().Be("prod_2");
        body.GetProperty("proration_behavior").GetString().Should().Be(behaviour);
        body.TryGetProperty("seats", out _).Should().BeFalse();
    }

    [Fact]
    public async Task A_change_of_product_and_seats_is_two_patches_and_a_same_product_change_only_the_seats()
    {
        var fake = new FakePolar()
            .Answer(HttpStatusCode.OK, Polar.SubscriptionJson(extra: "\"seats\": 3,"))
            .Answer(HttpStatusCode.OK, Polar.SubscriptionJson(productId: "prod_2", extra: "\"seats\": 3,"))
            .Answer(HttpStatusCode.OK, Polar.SubscriptionJson(productId: "prod_2", extra: "\"seats\": 5,"));

        (await Polar.Provider(fake).ChangeSubscriptionAsync(Change(seats: 5), Ct)).IsSuccess.Should().BeTrue();

        fake.Requests.Should().HaveCount(3);
        fake.Requests[2].Json.GetProperty("seats").GetInt32().Should().Be(5);
        fake.Requests[2].Json.TryGetProperty("product_id", out _).Should().BeFalse();

        var seatsOnly = new FakePolar()
            .Answer(HttpStatusCode.OK, Polar.SubscriptionJson(extra: "\"seats\": 3,"))
            .Answer(HttpStatusCode.OK, Polar.SubscriptionJson(extra: "\"seats\": 4,"));
        (await Polar.Provider(seatsOnly).ChangeSubscriptionAsync(Change(product: "prod_1", seats: 4), Ct)).IsSuccess.Should().BeTrue();
        seatsOnly.Requests.Should().HaveCount(2);
        seatsOnly.Requests[1].Json.GetProperty("seats").GetInt32().Should().Be(4);
    }

    [Fact]
    public async Task A_change_for_the_next_period_comes_back_scheduled()
    {
        var pending = """ "pending_update": { "id": "pu_1", "product_id": "prod_2", "seats": null, "applies_at": "2027-01-01T00:00:00Z" },""";
        var fake = new FakePolar()
            .Answer(HttpStatusCode.OK, Polar.SubscriptionJson())
            .Answer(HttpStatusCode.OK, Polar.SubscriptionJson(extra: pending));

        var result = await Polar.Provider(fake).ChangeSubscriptionAsync(Change(proration: ProviderProration.NextPeriod), Ct);

        fake.Requests[1].Json.GetProperty("proration_behavior").GetString().Should().Be("next_period");
        result.Value!.Status.Should().Be(ProviderChangeStatus.Scheduled);
        result.Value.EffectiveAt.Should().Be(new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc));
    }

    [Theory]
    [InlineData(HttpStatusCode.PaymentRequired)]
    [InlineData(HttpStatusCode.Conflict)]
    public async Task A_declined_payment_or_a_held_change_is_a_conflict(HttpStatusCode status)
    {
        var fake = new FakePolar().Answer(HttpStatusCode.OK, Polar.SubscriptionJson()).Answer(status, """{ "error": "PaymentFailed" }""");

        var result = await Polar.Provider(fake).ChangeSubscriptionAsync(Change(), Ct);

        result.Error!.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        fake.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task Withdrawing_a_pending_change_clears_it()
    {
        var fake = new FakePolar().Answer(HttpStatusCode.OK, Polar.SubscriptionJson());

        (await Polar.Provider(fake).CancelPendingChangeAsync("sub_1", Ct)).Should().BeNull();

        fake.Requests.Single().Method.Should().Be(HttpMethod.Patch);
        fake.Requests.Single().Body.Should().Be("""{"pending_update":null}""");
    }
}
