using System.Net;
using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;
using Microsoft.Extensions.Logging.Abstractions;

namespace MasonLab.Subscriptions.Stripe.Tests;

public sealed class ProviderTests
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static PaymentCheckoutRequest Checkout() => new(
        Stripe.SubscriberId, Stripe.SubscriptionId, Stripe.PriceId, "price_basic", "USD", "Acme Ltd", "billing@example.com", new Uri("https://app.example.com/billing"))
    {
        ProviderDiscountId = "coupon_intro",
        Quantity = 3,
        IdempotencyKey = "checkout-1",
    };

    [Fact]
    public async Task A_checkout_opens_a_stamped_subscription_session_with_the_callers_key()
    {
        var fake = new FakeStripe().Answer(HttpStatusCode.OK, """{ "id": "cs_1", "url": "https://checkout.stripe.test/c/cs_1" }""");

        var result = await Stripe.Provider(fake, Stripe.Options(o => o.AutomaticTax = true)).CreateCheckoutAsync(Checkout(), Ct);

        result.Value!.Url.Should().Be(new Uri("https://checkout.stripe.test/c/cs_1"));
        var request = fake.Requests.Single();
        (request.Method, request.PathAndQuery, request.IdempotencyKey).Should().Be((HttpMethod.Post, "/v1/checkout/sessions", "checkout-1"));
        request.Authorization.Should().Be("Bearer sk_test_key");
        request.Version.Should().Be(StripeOptions.DefaultApiVersion);
        request.Form.Should().Contain(new Dictionary<string, string>
        {
            ["mode"] = "subscription",
            ["line_items[0][price]"] = "price_basic",
            ["line_items[0][quantity]"] = "3",
            ["currency"] = "usd",
            ["client_reference_id"] = Stripe.SubscriberId,
            ["customer_email"] = "billing@example.com",
            ["discounts[0][coupon]"] = "coupon_intro",
            ["automatic_tax[enabled]"] = "true",
            ["metadata[subscription_id]"] = Stripe.SubscriptionId.ToString(),
            ["subscription_data[metadata][subscriber_id]"] = Stripe.SubscriberId,
            ["subscription_data[metadata][price_id]"] = Stripe.PriceId.ToString(),
            ["subscription_data[metadata][subscription_id]"] = Stripe.SubscriptionId.ToString(),
        });
        request.Form.Should().NotContainKey("tax_id_collection[enabled]");
    }

    [Fact]
    public async Task A_one_off_checkout_stamps_its_purchase_on_the_payment_and_makes_its_own_key()
    {
        var fake = new FakeStripe().Answer(HttpStatusCode.OK, """{ "url": "https://checkout.stripe.test/c/cs_2" }""");
        var request = new OneOffCheckoutRequest(
            Stripe.SubscriberId, Stripe.PurchaseId, Stripe.PriceId, "price_once", "PKR", "Acme Ltd", null, new Uri("https://app.example.com/done"))
        {
            // A promotion code instead of a coupon has its own field, tested on the subscription checkout below.
        };

        (await Stripe.Provider(fake, Stripe.Options(o => o.BusinessCustomers = true)).CreateOneOffCheckoutAsync(request, Ct)).IsSuccess.Should().BeTrue();

        var form = fake.Requests.Single().Form;
        form["mode"].Should().Be("payment");
        form["payment_intent_data[metadata][purchase_id]"].Should().Be(Stripe.PurchaseId.ToString());
        form["tax_id_collection[enabled]"].Should().Be("true");
        form.Should().NotContainKey("customer_email");
        Guid.TryParse(fake.Requests.Single().IdempotencyKey, out _).Should().BeTrue();

        var promo = new FakeStripe().Answer(HttpStatusCode.OK, """{ "url": "https://checkout.stripe.test/c/cs_3" }""");
        await Stripe.Provider(promo).CreateCheckoutAsync(Checkout() with { ProviderDiscountId = "promo_1" }, Ct);
        promo.Requests.Single().Form["discounts[0][promotion_code]"].Should().Be("promo_1");
    }

    [Fact]
    public async Task A_checkout_lets_the_buyer_change_the_quantity_within_the_bounds()
    {
        var fake = new FakeStripe().Answer(HttpStatusCode.OK, """{ "url": "https://checkout.stripe.test/c/cs_4" }""");

        (await Stripe.Provider(fake).CreateCheckoutAsync(Checkout() with { MinQuantity = 2, MaxQuantity = 10 }, Ct)).IsSuccess.Should().BeTrue();

        fake.Requests.Single().Form.Should().Contain(new Dictionary<string, string>
        {
            ["line_items[0][quantity]"] = "3",
            ["line_items[0][adjustable_quantity][enabled]"] = "true",
            ["line_items[0][adjustable_quantity][minimum]"] = "2",
            ["line_items[0][adjustable_quantity][maximum]"] = "10",
        });

        var fixedQuantity = new FakeStripe().Answer(HttpStatusCode.OK, """{ "url": "https://checkout.stripe.test/c/cs_5" }""");
        await Stripe.Provider(fixedQuantity).CreateCheckoutAsync(Checkout(), Ct);
        fixedQuantity.Requests.Single().Form.Should().NotContainKey("line_items[0][adjustable_quantity][enabled]");

        var refused = new FakeStripe();
        (await Stripe.Provider(refused).CreateCheckoutAsync(Checkout() with { MinQuantity = 5, MaxQuantity = 10 }, Ct)).Error!.Code
            .Should().Be(SubscriptionErrorCodes.Validation);
        refused.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task A_price_is_read_with_its_product_and_currency_options()
    {
        var fake = new FakeStripe().Answer(HttpStatusCode.OK, """{ "id": "price_1", "active": true, "currency": "usd", "unit_amount": 900, "recurring": { "interval": "month", "interval_count": 1 }, "product": { "name": "Pro", "active": true } }""");

        var product = await Stripe.Provider(fake).GetProductAsync("price_1", Ct);

        product.Value!.Should().Match<ProviderProduct>(p => p.Name == "Pro" && p.Interval == BillingInterval.Monthly && !p.IsArchived);
        fake.Requests.Single().PathAndQuery.Should().Be("/v1/prices/price_1?expand[]=product&expand[]=currency_options");
    }

    [Fact]
    public async Task A_read_subscription_is_dated_when_it_was_read()
    {
        var fake = new FakeStripe().Answer(HttpStatusCode.OK, Stripe.SubscriptionJson());

        var state = await Stripe.Provider(fake).GetSubscriptionAsync("sub_1", Ct);

        state.Value!.ModifiedAt.Should().Be(Stripe.Now.UtcDateTime);
        fake.Requests.Single().IdempotencyKey.Should().BeNull("a read needs none");
    }

    [Fact]
    public async Task The_portal_opens_by_customer_and_refuses_without_one()
    {
        var fake = new FakeStripe().Answer(HttpStatusCode.OK, """{ "url": "https://billing.stripe.test/p/session_1" }""");
        var returnUrl = new Uri("https://app.example.com/billing");

        (await Stripe.Provider(fake).GetPortalLinkAsync(new PaymentPortalRequest(Stripe.SubscriberId, returnUrl), Ct)).Error!.Code
            .Should().Be(SubscriptionErrorCodes.Validation);
        var link = await Stripe.Provider(fake).GetPortalLinkAsync(new PaymentPortalRequest(Stripe.SubscriberId, returnUrl) { ProviderCustomerId = "cus_1" }, Ct);

        link.Value.Should().Be(new Uri("https://billing.stripe.test/p/session_1"));
        fake.Requests.Single().Form.Should().Contain(new Dictionary<string, string> { ["customer"] = "cus_1", ["return_url"] = returnUrl.AbsoluteUri });
    }

    [Theory]
    [InlineData(true, "true")]
    [InlineData(false, "false")]
    public async Task Cancel_at_period_end_is_set_and_withdrawn(bool cancel, string sent)
    {
        var fake = new FakeStripe().Answer(HttpStatusCode.OK, Stripe.SubscriptionJson());

        (await Stripe.Provider(fake).SetCancelAtPeriodEndAsync("sub_1", cancel, Ct)).Should().BeNull();

        fake.Requests.Single().Form["cancel_at_period_end"].Should().Be(sent);
    }

    [Fact]
    public async Task A_change_charged_now_waits_for_its_payment_and_hands_back_the_invoice_page()
    {
        var held = Stripe.SubscriptionJson(pending: """{ "expires_at": 1796166000, "subscription_items": [ { "price": "price_team", "quantity": 5 } ] }""")
            .Replace("\"latest_invoice\": \"in_latest\"", "\"latest_invoice\": { \"id\": \"in_2\", \"hosted_invoice_url\": \"https://invoice.stripe.test/i/in_2\" }", StringComparison.Ordinal);
        var fake = new FakeStripe().Answer(HttpStatusCode.OK, Stripe.SubscriptionJson()).Answer(HttpStatusCode.OK, held);

        var result = await Stripe.Provider(fake).ChangeSubscriptionAsync(
            new ProviderSubscriptionChange("sub_1", Stripe.PriceId, "price_team", 5, ProviderProration.ChargeNow) { IdempotencyKey = "change-1" }, Ct);

        result.Value.Should().Be(new ProviderChangeResult(ProviderChangeStatus.AwaitingPayment)
        {
            PaymentUrl = new Uri("https://invoice.stripe.test/i/in_2"),
            EffectiveAt = DateTimeOffset.FromUnixTimeSeconds(1796166000).UtcDateTime,
        });
        var update = fake.Requests[1];
        update.IdempotencyKey.Should().Be("change-1");
        update.Form.Should().Contain(new Dictionary<string, string>
        {
            ["items[0][id]"] = "si_1",
            ["items[0][price]"] = "price_team",
            ["items[0][quantity]"] = "5",
            ["proration_behavior"] = "always_invoice",
            ["payment_behavior"] = "pending_if_incomplete",
            ["expand[]"] = "latest_invoice",
        });
    }

    [Fact]
    public async Task A_change_on_the_next_invoice_applies_at_once()
    {
        var fake = new FakeStripe().Answer(HttpStatusCode.OK, Stripe.SubscriptionJson()).Answer(HttpStatusCode.OK, Stripe.SubscriptionJson(price: "price_team"));

        var result = await Stripe.Provider(fake).ChangeSubscriptionAsync(
            new ProviderSubscriptionChange("sub_1", Stripe.PriceId, "price_team", null, ProviderProration.NextInvoice), Ct);

        result.Value.Should().Be(new ProviderChangeResult(ProviderChangeStatus.Applied));
        fake.Requests[1].Form["proration_behavior"].Should().Be("create_prorations");
        fake.Requests[1].Form.Should().NotContainKeys("payment_behavior", "items[0][quantity]");
    }

    [Fact]
    public async Task A_change_for_the_renewal_is_a_schedule_released_after_its_second_phase()
    {
        var fake = new FakeStripe()
            .Answer(HttpStatusCode.OK, Stripe.SubscriptionJson(quantity: 2))
            .Answer(HttpStatusCode.OK, """{ "id": "price_yearly", "recurring": { "interval": "year", "interval_count": 1 } }""")
            .Answer(HttpStatusCode.OK, """{ "id": "sub_sched_1" }""")
            .Answer(HttpStatusCode.OK, """{ "id": "sub_sched_1" }""");

        var result = await Stripe.Provider(fake).ChangeSubscriptionAsync(
            new ProviderSubscriptionChange("sub_1", Stripe.PriceId, "price_yearly", null, ProviderProration.NextPeriod), Ct);

        result.Value.Should().Be(new ProviderChangeResult(ProviderChangeStatus.Scheduled) { EffectiveAt = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc) });
        fake.Requests[2].Form["from_subscription"].Should().Be("sub_1");
        fake.Requests[3].PathAndQuery.Should().Be("/v1/subscription_schedules/sub_sched_1");
        fake.Requests[3].Form.Should().Contain(new Dictionary<string, string>
        {
            ["end_behavior"] = "release",
            ["phases[0][items][0][price]"] = "price_basic",
            ["phases[0][items][0][quantity]"] = "2",
            ["phases[0][end_date]"] = Stripe.PeriodEnd.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["phases[1][items][0][price]"] = "price_yearly",
            ["phases[1][items][0][quantity]"] = "2",
            ["phases[1][duration][interval]"] = "year",
        });
    }

    [Fact]
    public async Task A_subscription_with_several_items_is_not_changed_and_a_declined_card_is_a_conflict()
    {
        var twoItems = Stripe.SubscriptionJson().Replace("} ] }", "}, { \"id\": \"si_2\", \"price\": { \"id\": \"price_addon\" } } ] }", StringComparison.Ordinal);
        var several = new FakeStripe().Answer(HttpStatusCode.OK, twoItems);
        (await Stripe.Provider(several).ChangeSubscriptionAsync(
            new ProviderSubscriptionChange("sub_1", Stripe.PriceId, "price_team", null, ProviderProration.ChargeNow), Ct)).Error!.Code
            .Should().Be(SubscriptionErrorCodes.Validation);

        var declined = new FakeStripe()
            .Answer(HttpStatusCode.OK, Stripe.SubscriptionJson())
            .Answer(HttpStatusCode.PaymentRequired, """{ "error": { "type": "card_error", "code": "card_declined", "decline_code": "insufficient_funds", "message": "Your card has insufficient funds." } }""");
        var error = (await Stripe.Provider(declined).ChangeSubscriptionAsync(
            new ProviderSubscriptionChange("sub_1", Stripe.PriceId, "price_team", null, ProviderProration.ChargeNow), Ct)).Error!;
        error.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        error.Message.Should().Contain("insufficient_funds");
    }

    [Fact]
    public async Task Withdrawing_a_pending_change_voids_its_invoice_and_releases_its_schedule()
    {
        var fake = new FakeStripe()
            .Answer(HttpStatusCode.OK, Stripe.SubscriptionJson(schedule: "\"sub_sched_1\"", pending: """{ "expires_at": 1796166000 }"""))
            .Answer(HttpStatusCode.OK, """{ "id": "in_latest", "status": "void" }""")
            .Answer(HttpStatusCode.OK, """{ "id": "sub_sched_1" }""");

        (await Stripe.Provider(fake).CancelPendingChangeAsync("sub_1", Ct)).Should().BeNull();

        fake.Requests.Select(r => r.PathAndQuery).Should().Equal(
            "/v1/subscriptions/sub_1", "/v1/invoices/in_latest/void", "/v1/subscription_schedules/sub_sched_1/release");
    }

    [Fact]
    public async Task An_invoice_refund_looks_up_its_payment_then_refunds_it_once()
    {
        var fake = new FakeStripe()
            .Answer(HttpStatusCode.OK, """{ "id": "in_1", "payments": { "data": [ { "status": "paid", "payment": { "type": "payment_intent", "payment_intent": "pi_1" } } ] } }""")
            .Answer(HttpStatusCode.OK, """{ "id": "re_1", "status": "pending" }""");

        var refund = await Stripe.Provider(fake).RefundAsync(new ProviderRefundRequest("in_1", 4.5m, "USD", "Duplicate charge") { IdempotencyKey = "refund-1" }, Ct);

        refund.Value.Should().Be(new ProviderRefund("re_1", RefundStatus.Pending));
        fake.Requests[0].PathAndQuery.Should().Be("/v1/invoices/in_1?expand[]=payments");
        fake.Requests[1].IdempotencyKey.Should().Be("refund-1");
        fake.Requests[1].Form.Should().Contain(new Dictionary<string, string>
        {
            ["payment_intent"] = "pi_1",
            ["amount"] = "450",
            ["reason"] = "requested_by_customer",
            ["metadata[reason]"] = "Duplicate charge",
        });

        var direct = new FakeStripe().Answer(HttpStatusCode.OK, """{ "id": "re_2", "status": "succeeded" }""");
        (await Stripe.Provider(direct).RefundAsync(new ProviderRefundRequest("pi_9", 25m, "PKR", "Returned"), Ct)).Value!.Status.Should().Be(RefundStatus.Succeeded);
        direct.Requests.Single().Form["payment_intent"].Should().Be("pi_9");
    }

    [Fact]
    public async Task An_invoice_paid_without_a_payment_has_nothing_to_refund()
    {
        var fake = new FakeStripe().Answer(HttpStatusCode.OK, """{ "id": "in_1", "payments": { "data": [] } }""");

        (await Stripe.Provider(fake).RefundAsync(new ProviderRefundRequest("in_1", 4.5m, "USD", "Goodwill"), Ct)).Error!.Code
            .Should().Be(SubscriptionErrorCodes.NotFound);
        fake.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task A_refund_or_dispute_is_resolved_to_the_invoice_its_payment_paid()
    {
        var facts = new PaymentEventFacts(PaymentEventKind.Refund, null, null)
        {
            Refund = new ProviderRefundReport("re_1", "pi_1", null, 400, "USD", RefundStatus.Succeeded, Stripe.Now.UtcDateTime),
        };
        var envelope = new PaymentWebhookEnvelope("evt_1", "refund.updated", "{}");
        var fake = new FakeStripe()
            .Answer(HttpStatusCode.OK, """{ "data": [ { "invoice": "in_7", "payment": { "payment_intent": "pi_1" } } ] }""")
            .Answer(HttpStatusCode.OK, """{ "data": [] }""");

        (await Stripe.Provider(fake).ResolveAsync(envelope, facts, Ct)).Value!.Refund!.OrderId.Should().Be("in_7");
        (await Stripe.Provider(fake).ResolveAsync(envelope, facts, Ct)).Value!.Refund!.OrderId.Should().Be("pi_1", "a one-off payment paid no invoice");
        fake.Requests[0].PathAndQuery.Should().Be("/v1/invoice_payments?limit=1&payment[type]=payment_intent&payment[payment_intent]=pi_1");

        var untouched = new FakeStripe();
        var subscription = new PaymentEventFacts(PaymentEventKind.Subscription, "sub_1", null);
        (await Stripe.Provider(untouched).ResolveAsync(envelope, subscription, Ct)).Value.Should().BeSameAs(subscription);
        untouched.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, SubscriptionErrorCodes.ProviderSetup)]
    [InlineData(HttpStatusCode.Forbidden, SubscriptionErrorCodes.ProviderSetup)]
    [InlineData(HttpStatusCode.NotFound, SubscriptionErrorCodes.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests, SubscriptionErrorCodes.ProviderUnavailable)]
    [InlineData(HttpStatusCode.InternalServerError, SubscriptionErrorCodes.ProviderUnavailable)]
    [InlineData(HttpStatusCode.BadRequest, SubscriptionErrorCodes.Conflict)]
    [InlineData(HttpStatusCode.Conflict, SubscriptionErrorCodes.Conflict)]
    public async Task Answers_map_to_errors_the_caller_can_act_on(HttpStatusCode status, string code)
    {
        var fake = new FakeStripe().Answer(status, """{ "error": { "type": "invalid_request_error", "code": "resource_missing", "param": "id" } }""");

        (await Stripe.Provider(fake).GetSubscriptionAsync("sub_1", Ct)).Error!.Code.Should().Be(code);
    }

    [Fact]
    public async Task A_throttled_call_says_when_to_come_back()
    {
        var fake = new FakeStripe().Answer(HttpStatusCode.TooManyRequests);

        var error = (await Stripe.Provider(fake).GetSubscriptionAsync("sub_1", Ct)).Error!;

        error.RetryAt.Should().BeAfter(Stripe.Now.UtcDateTime);
    }

    [Fact]
    public async Task A_refused_field_is_named_with_the_code_not_the_value()
    {
        var fake = new FakeStripe().Answer(HttpStatusCode.BadRequest, """{ "error": { "type": "invalid_request_error", "code": "email_invalid", "param": "customer_email", "message": "Invalid email address: billing@exam ple.com" } }""");

        var error = (await Stripe.Provider(fake).CreateCheckoutAsync(Checkout(), Ct)).Error!;

        error.FieldErrors!["customer_email"].Should().Equal("email_invalid");
        error.Message.Should().NotContain("exam ple");
    }

    [Fact]
    public async Task Without_a_key_nothing_is_called_and_an_unreachable_Stripe_is_unavailable()
    {
        var fake = new FakeStripe();
        (await Stripe.Provider(fake, Stripe.Options(o => o.SecretKey = null)).GetSubscriptionAsync("sub_1", Ct)).Error!.Code
            .Should().Be(SubscriptionErrorCodes.ProviderSetup);
        fake.Requests.Should().BeEmpty();

        var down = new FakeStripe().Throw(new HttpRequestException("connection refused"));
        (await Stripe.Provider(down).GetSubscriptionAsync("sub_1", Ct)).Error!.Code.Should().Be(SubscriptionErrorCodes.ProviderUnavailable);
    }

    [Fact]
    public async Task A_subscribers_subscriptions_are_found_by_the_stamped_metadata_across_pages()
    {
        var fake = new FakeStripe()
            .Answer(HttpStatusCode.OK, $$"""{ "object": "search_result", "data": [ {{Stripe.SubscriptionJson()}} ], "has_more": true, "next_page": "pg_2" }""")
            .Answer(HttpStatusCode.OK, $$"""{ "object": "search_result", "data": [ {{Stripe.SubscriptionJson()}} ], "has_more": false, "next_page": null }""");

        var listed = await Stripe.Provider(fake).ListCustomerSubscriptionsAsync("acct'7", Ct);

        listed.Value.Should().HaveCount(2);
        fake.Requests.Select(r => r.PathAndQuery).Should().Equal(
            "/v1/subscriptions/search?query=metadata['subscriber_id']:'acct\\'7'&limit=100",
            "/v1/subscriptions/search?query=metadata['subscriber_id']:'acct\\'7'&limit=100&page=pg_2");
    }

    public static TheoryData<Exception> PipelineRefusals() =>
    [
        new Polly.Timeout.TimeoutRejectedException(),
        new Polly.CircuitBreaker.BrokenCircuitException(),
        new Polly.CircuitBreaker.IsolatedCircuitException(),
    ];

    [Theory]
    [MemberData(nameof(PipelineRefusals))]
    public async Task A_call_the_resilience_pipeline_refuses_is_unavailable_not_an_exception(Exception refusal)
    {
        var fake = new FakeStripe().Throw(refusal);

        (await Stripe.Provider(fake).GetSubscriptionAsync("sub_1", Ct)).Error!.Code.Should().Be(SubscriptionErrorCodes.ProviderUnavailable);
    }

    [Fact]
    public async Task A_slow_Stripe_is_cut_off_at_the_call_timeout()
    {
        var provider = new StripePaymentProvider(
            new HttpClient(new SlowHandler()),
            new StaticOptions(Stripe.Options(o => o.CallTimeout = TimeSpan.FromMilliseconds(50))),
            new FixedClock(Stripe.Now),
            NullLogger<StripePaymentProvider>.Instance);

        (await provider.GetSubscriptionAsync("sub_1", Ct)).Error!.Code.Should().Be(SubscriptionErrorCodes.ProviderUnavailable);
    }

    private sealed class SlowHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
