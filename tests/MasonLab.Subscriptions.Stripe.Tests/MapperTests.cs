using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Stripe.Tests;

public sealed class MapperTests
{
    private static readonly DateTime Start = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime End = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static PaymentEventFacts Map(string type, string data) => StripeEventMapper.Map(type, Stripe.Event(type, data)).Value!;

    [Fact]
    public void A_subscription_event_reads_its_item_price_seats_period_and_stamps()
    {
        var facts = Map("customer.subscription.updated", Stripe.SubscriptionJson(price: "price_team", quantity: 4));

        facts.Kind.Should().Be(PaymentEventKind.Subscription);
        facts.ProviderSubscriptionId.Should().Be("sub_1");
        facts.SubscriberId.Should().Be(Stripe.SubscriberId);
        facts.Subscription.Should().Be(new ProviderSubscriptionState(
            "sub_1", "cus_1", Stripe.SubscriberId, Stripe.PriceId, "price_team", ProviderStatus.Active, false, false, Start, End, Stripe.Now.UtcDateTime)
        {
            LocalSubscriptionId = Stripe.SubscriptionId,
            Quantity = 4,
        });
    }

    [Theory]
    [InlineData("canceled", ProviderStatus.Canceled, true)]
    [InlineData("incomplete_expired", ProviderStatus.Incomplete, true)]
    [InlineData("past_due", ProviderStatus.PastDue, false)]
    [InlineData("trialing", ProviderStatus.Trialing, false)]
    [InlineData("unpaid", ProviderStatus.Unpaid, false)]
    [InlineData("paused", ProviderStatus.Paused, false)]
    public void Statuses_map_and_a_canceled_subscription_has_ended(string status, ProviderStatus expected, bool ended)
    {
        var state = Map("customer.subscription.updated", Stripe.SubscriptionJson(status)).Subscription!;

        (state.Status, state.Ended).Should().Be((expected, ended));
    }

    [Fact]
    public void A_cancel_date_counts_as_cancelling_and_a_change_held_for_payment_is_reported()
    {
        var pending = """{ "expires_at": 1796166000, "subscription_items": [ { "id": "si_1", "price": "price_team", "quantity": 3 } ] }""";
        var json = Stripe.SubscriptionJson(pending: pending).Replace("\"cancel_at\": null", "\"cancel_at\": 1798761600", StringComparison.Ordinal);

        var state = StripeSubscriptionMapper.Map(Stripe.Parse(json), Stripe.Now.UtcDateTime)!;

        state.CancelAtPeriodEnd.Should().BeTrue();
        state.PendingChange.Should().Be(new ProviderPendingChange("price_team", 3, AwaitingPayment: true, DateTimeOffset.FromUnixTimeSeconds(1796166000).UtcDateTime));
    }

    [Fact]
    public void A_paid_invoice_is_an_order_for_the_period_its_renewal_line_covers()
    {
        var facts = Map("invoice.paid", Stripe.InvoiceJson());

        facts.Kind.Should().Be(PaymentEventKind.OrderPaid);
        facts.ProviderSubscriptionId.Should().Be("sub_1");
        facts.Order.Should().Be(new ProviderOrder("in_1", "sub_1", "cus_1", Stripe.SubscriberId, 900, "USD", Start.AddMinutes(1), Start, End)
        {
            DiscountAmountMinor = 100,
            Quantity = 3,
            LocalSubscriptionId = Stripe.SubscriptionId,
        });
    }

    [Fact]
    public void An_upgrade_invoice_is_prorated_and_takes_the_period_of_its_proration_lines()
    {
        var lines = $$"""
            { "id": "il_1", "period": { "start": {{Stripe.PeriodStart + 86400}}, "end": {{Stripe.PeriodEnd}} },
              "parent": { "subscription_item_details": { "proration": true } } }
            """;

        var order = Map("invoice.paid", Stripe.InvoiceJson("subscription_update", lines)).Order!;

        order.IsProrated.Should().BeTrue();
        (order.PeriodStart, order.PeriodEnd).Should().Be((Start.AddDays(1), End));
        order.Quantity.Should().BeNull();
    }

    [Fact]
    public void An_invoice_no_subscription_raised_is_ignored()
    {
        Map("invoice.paid", Stripe.InvoiceJson(subscription: "null")).Should().BeSameAs(PaymentEventFacts.Ignored);
    }

    [Fact]
    public void A_refund_names_its_payment_until_resolved()
    {
        var facts = Map("refund.updated", """
            { "id": "re_1", "object": "refund", "amount": 400, "currency": "usd", "status": "succeeded", "payment_intent": "pi_1", "charge": "ch_1", "created": 1796083260 }
            """);

        facts.Kind.Should().Be(PaymentEventKind.Refund);
        facts.Refund.Should().Be(new ProviderRefundReport("re_1", "pi_1", null, 400, "USD", RefundStatus.Succeeded, Start.AddMinutes(1)));
    }

    [Theory]
    [InlineData("charge.dispute.created", "needs_response", DisputeOutcome.Open)]
    [InlineData("charge.dispute.closed", "lost", DisputeOutcome.Lost)]
    [InlineData("charge.dispute.closed", "won", DisputeOutcome.Won)]
    [InlineData("charge.dispute.closed", "warning_closed", DisputeOutcome.Won)]
    public void Disputes_map_their_outcome(string type, string status, DisputeOutcome outcome)
    {
        var facts = Map(type, $$"""{ "id": "dp_1", "amount": 900, "currency": "usd", "status": "{{status}}", "payment_intent": "pi_1" }""");

        facts.Dispute.Should().Be(new ProviderDisputeReport("dp_1", "pi_1", null, 900, "USD", outcome, Stripe.Now.UtcDateTime));
    }

    [Fact]
    public void A_paid_one_off_checkout_is_a_one_off_order_and_a_subscription_checkout_is_ignored()
    {
        var session = $$"""
            { "id": "cs_1", "mode": "payment", "payment_status": "paid", "payment_intent": "pi_9", "amount_total": 2500, "currency": "pkr",
              "total_details": { "amount_discount": 500 }, "client_reference_id": "{{Stripe.SubscriberId}}", "metadata": { "purchase_id": "{{Stripe.PurchaseId}}" } }
            """;

        var facts = Map("checkout.session.completed", session);

        facts.Kind.Should().Be(PaymentEventKind.OneOffOrderPaid);
        facts.OneOffOrder.Should().Be(new ProviderOneOffOrder("pi_9", Stripe.PurchaseId, Stripe.SubscriberId, 2500, "PKR", Stripe.Now.UtcDateTime) { DiscountAmountMinor = 500 });
        Map("checkout.session.completed", """{ "id": "cs_2", "mode": "subscription", "payment_status": "paid" }""").Should().BeSameAs(PaymentEventFacts.Ignored);
        Map("checkout.session.completed", session.Replace("\"paid\"", "\"unpaid\"", StringComparison.Ordinal)).Should().BeSameAs(PaymentEventFacts.Ignored);
    }

    [Fact]
    public void Other_events_are_ignored_and_unreadable_ones_refused()
    {
        Map("customer.created", """{ "id": "cus_1" }""").Should().BeSameAs(PaymentEventFacts.Ignored);
        StripeEventMapper.Map("invoice.paid", "not json").Error!.Code.Should().Be(SubscriptionErrorCodes.Validation);
        StripeEventMapper.Map("customer.subscription.updated", Stripe.Event("customer.subscription.updated", """{ "id": "sub_1" }"""))
            .Error!.Code.Should().Be(SubscriptionErrorCodes.Validation);
    }

    [Fact]
    public void A_price_reads_its_product_interval_and_currency_options()
    {
        var product = StripeProductMapper.Map(Stripe.Parse("""
            { "id": "price_1", "active": true, "currency": "usd", "unit_amount": 900, "type": "recurring",
              "recurring": { "interval": "year", "interval_count": 1 },
              "product": { "id": "prod_1", "name": "Pro", "active": false },
              "currency_options": { "usd": { "unit_amount": 900 }, "pkr": { "unit_amount": 250000 } } }
            """))!;

        product.Should().BeEquivalentTo(new ProviderProduct("price_1", "Pro", true, true, BillingInterval.Yearly, "yearly",
            [new ProviderProductPrice("USD", 900), new ProviderProductPrice("PKR", 250000)]));
        StripeProductMapper.Map(Stripe.Parse("""{ "id": "price_2", "active": true, "currency": "usd", "unit_amount": 500, "recurring": { "interval": "month", "interval_count": 3 } }"""))!
            .Should().Match<ProviderProduct>(p => p.Interval == null && p.Cycle == "every 3 months" && p.Name == "price_2");
    }
}
