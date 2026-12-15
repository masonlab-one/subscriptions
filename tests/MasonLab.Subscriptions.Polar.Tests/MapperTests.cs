using System.Text.Json;
using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Polar.Tests;

public sealed class MapperTests
{
    private static PaymentEventFacts Map(string type, string data)
    {
        var result = PolarEventMapper.Map(type, Polar.Event(type, data));
        result.IsSuccess.Should().BeTrue();
        return result.Value!;
    }

    private const string PaidOrder = """
        {
          "id": "ord_1", "paid": true, "customer_id": "cus_1", "subscription_id": "sub_1",
          "net_amount": 2500, "discount_amount": 500, "currency": "usd", "billing_reason": "subscription_cycle",
          "created_at": "2027-01-01T00:00:03Z",
          "customer": { "external_id": "acct-42" },
          "subscription": { "current_period_start": "2027-01-01T00:00:00Z", "current_period_end": "2027-02-01T00:00:00Z" },
          "items": [ { "proration": false } ],
          "metadata": { "subscription_id": "6f1d2c3b-0000-7000-8000-000000000001" }
        }
        """;

    [Fact]
    public void A_subscription_event_carries_the_subscription_and_its_subscriber()
    {
        var facts = Map("subscription.updated", Polar.SubscriptionJson());

        facts.Kind.Should().Be(PaymentEventKind.Subscription);
        facts.ProviderSubscriptionId.Should().Be("sub_1");
        facts.SubscriberId.Should().Be(Polar.SubscriberId);
        facts.Subscription!.Status.Should().Be(ProviderStatus.Active);
        facts.Subscription.PriceId.Should().Be(Polar.PriceId);
        facts.Subscription.LocalSubscriptionId.Should().Be(Polar.SubscriptionId);
    }

    [Fact]
    public void A_paid_subscription_order_is_a_payment_for_its_period()
    {
        var facts = Map("order.paid", PaidOrder);

        facts.Kind.Should().Be(PaymentEventKind.OrderPaid);
        facts.SubscriberId.Should().Be(Polar.SubscriberId);
        facts.Order.Should().BeEquivalentTo(new ProviderOrder(
            "ord_1", "sub_1", "cus_1", Polar.SubscriberId, 2500, "USD",
            new DateTime(2027, 1, 1, 0, 0, 3, DateTimeKind.Utc),
            new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc))
        { DiscountAmountMinor = 500, IsProrated = false, LocalSubscriptionId = new Guid("6f1d2c3b-0000-7000-8000-000000000001") });
    }

    [Theory]
    [InlineData("\"billing_reason\": \"subscription_cycle\"", "\"billing_reason\": \"subscription_update\"")]
    [InlineData("\"proration\": false", "\"proration\": true")]
    public void An_order_for_a_mid_period_change_is_prorated(string from, string to) =>
        Map("order.paid", PaidOrder.Replace(from, to, StringComparison.Ordinal)).Order!.IsProrated.Should().BeTrue();

    [Fact]
    public void An_unpaid_order_is_ignored() =>
        Map("order.paid", PaidOrder.Replace("\"paid\": true", "\"paid\": false", StringComparison.Ordinal)).Kind.Should().Be(PaymentEventKind.Ignored);

    [Fact]
    public void A_one_off_order_settles_the_purchase_its_checkout_named()
    {
        var facts = Map("order.paid", $$"""
            { "id": "ord_2", "paid": true, "subscription_id": null, "net_amount": 990, "currency": "eur",
              "created_at": "2026-12-01T10:00:00Z", "metadata": { "purchase_id": "{{Polar.PurchaseId}}", "subscriber_id": "acct-42" } }
            """);

        facts.Kind.Should().Be(PaymentEventKind.OneOffOrderPaid);
        facts.OneOffOrder!.PurchaseId.Should().Be(Polar.PurchaseId);
        facts.OneOffOrder.Currency.Should().Be("EUR");
        facts.SubscriberId.Should().Be(Polar.SubscriberId);
    }

    [Fact]
    public void A_one_off_order_this_library_did_not_check_out_is_ignored() =>
        Map("order.paid", """{ "id": "ord_3", "paid": true, "net_amount": 1, "currency": "usd", "created_at": "2026-12-01T10:00:00Z" }""")
            .Kind.Should().Be(PaymentEventKind.Ignored);

    [Fact]
    public void A_refund_event_reports_the_refund()
    {
        var facts = Map("refund.created", """
            { "id": "re_1", "order_id": "ord_1", "subscription_id": "sub_1", "amount": 1200, "currency": "usd",
              "status": "succeeded", "created_at": "2026-12-02T00:00:00Z" }
            """);

        facts.Kind.Should().Be(PaymentEventKind.Refund);
        facts.Refund.Should().BeEquivalentTo(new ProviderRefundReport(
            "re_1", "ord_1", "sub_1", 1200, "USD", RefundStatus.Succeeded, new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc)));
    }

    [Theory]
    [InlineData("lost", DisputeOutcome.Lost)]
    [InlineData("won", DisputeOutcome.Won)]
    [InlineData("needs_response", DisputeOutcome.Open)]
    public void A_refund_carrying_a_dispute_is_a_chargeback(string status, DisputeOutcome outcome)
    {
        var facts = Map("refund.updated", $$"""
            { "id": "re_2", "order_id": "ord_1", "subscription_id": "sub_1", "amount": 2500, "currency": "usd", "status": "succeeded",
              "created_at": "2026-12-03T00:00:00Z",
              "dispute": { "id": "dp_1", "status": "{{status}}", "amount": 2500, "currency": "usd", "created_at": "2026-12-03T00:00:00Z" } }
            """);

        facts.Kind.Should().Be(PaymentEventKind.Dispute);
        facts.Dispute!.Outcome.Should().Be(outcome);
        facts.Dispute.OrderId.Should().Be("ord_1");
    }

    [Fact]
    public void A_prevented_dispute_is_an_ordinary_refund() =>
        Map("refund.created", """
            { "id": "re_3", "order_id": "ord_1", "amount": 2500, "currency": "usd", "status": "pending", "created_at": "2026-12-03T00:00:00Z",
              "dispute": { "id": "dp_2", "status": "prevented", "amount": 2500, "currency": "usd", "created_at": "2026-12-03T00:00:00Z" } }
            """).Kind.Should().Be(PaymentEventKind.Refund);

    [Fact]
    public void Other_events_are_ignored() =>
        Map("checkout.created", """{ "id": "co_1" }""").Kind.Should().Be(PaymentEventKind.Ignored);

    [Fact]
    public void A_malformed_body_is_a_validation_error()
    {
        PolarEventMapper.Map("order.paid", Polar.Event("order.paid", """{ "paid": true, "subscription_id": "sub_1", "subscription": {} }"""))
            .Error!.Code.Should().Be(SubscriptionErrorCodes.Validation);
        PolarEventMapper.Map("order.paid", "not json").Error!.Code.Should().Be(SubscriptionErrorCodes.Validation);
    }

    [Theory]
    [InlineData("trialing", ProviderStatus.Trialing)]
    [InlineData("past_due", ProviderStatus.PastDue)]
    [InlineData("unpaid", ProviderStatus.Unpaid)]
    [InlineData("paused", ProviderStatus.Paused)]
    [InlineData("canceled", ProviderStatus.Canceled)]
    [InlineData("incomplete", ProviderStatus.Incomplete)]
    [InlineData("something_new", ProviderStatus.Incomplete)]
    public void Subscription_statuses_map(string status, ProviderStatus expected) =>
        PolarSubscriptionMapper.StatusOf(status).Should().Be(expected);

    [Fact]
    public void A_subscription_with_an_end_date_or_expired_checkout_has_ended()
    {
        PolarSubscriptionMapper.Map(Parse(Polar.SubscriptionJson("canceled", endedAt: "2026-12-05T00:00:00Z")))!.Ended.Should().BeTrue();
        PolarSubscriptionMapper.Map(Parse(Polar.SubscriptionJson("incomplete_expired")))!.Ended.Should().BeTrue();
        PolarSubscriptionMapper.Map(Parse(Polar.SubscriptionJson("active", cancelAtPeriodEnd: true)))!.Should()
            .Match<ProviderSubscriptionState>(s => !s.Ended && s.CancelAtPeriodEnd);
    }

    [Fact]
    public void A_subscription_without_a_period_is_not_read() =>
        PolarSubscriptionMapper.Map(Parse("""{ "id": "sub_1", "customer_id": "cus_1", "status": "active" }""")).Should().BeNull();

    [Fact]
    public void A_product_keeps_its_live_prices_and_cycle()
    {
        var product = PolarProductMapper.Map(Parse("""
            { "id": "prod_1", "name": "Team", "is_archived": false, "is_recurring": true, "recurring_interval": "month",
              "prices": [
                { "amount_type": "fixed", "price_amount": 2500, "price_currency": "usd", "is_archived": false },
                { "amount_type": "custom", "price_currency": "eur", "is_archived": false },
                { "amount_type": "fixed", "price_amount": 1, "price_currency": "gbp", "is_archived": true } ] }
            """))!;

        product.Interval.Should().Be(BillingInterval.Monthly);
        product.Cycle.Should().Be("monthly");
        product.Prices.Should().Equal(new ProviderProductPrice("USD", 2500), new ProviderProductPrice("EUR", null));
    }

    [Theory]
    [InlineData("""{ "id": "p", "is_recurring": true, "recurring_interval": "month", "recurring_interval_count": 3 }""", null, "every 3 months")]
    [InlineData("""{ "id": "p", "is_recurring": true, "prices": [ { "recurring_interval": "year" } ] }""", BillingInterval.Yearly, "yearly")]
    [InlineData("""{ "id": "p", "is_recurring": false }""", null, "one-time")]
    public void Product_cycles_read_as_words(string json, BillingInterval? interval, string cycle)
    {
        var product = PolarProductMapper.Map(Parse(json))!;

        product.Interval.Should().Be(interval);
        product.Cycle.Should().Be(cycle);
    }

    private static JsonElement Parse(string json) => Polar.Parse(json);
}
