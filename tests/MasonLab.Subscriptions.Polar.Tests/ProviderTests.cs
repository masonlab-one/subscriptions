using System.Net;
using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Infrastructure.Payments;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MasonLab.Subscriptions.Polar.Tests;

public sealed class ProviderTests
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static PaymentCheckoutRequest Checkout() => new(
        Polar.SubscriberId, Polar.SubscriptionId, Polar.PriceId, "prod_1", "USD", "Acme Ltd", "billing@example.com", new Uri("https://app.example.com/billing"))
    {
        ProviderDiscountId = "disc_1",
    };

    [Fact]
    public async Task A_checkout_refreshes_the_customer_then_opens_a_stamped_checkout()
    {
        var fake = new FakePolar().Answer(HttpStatusCode.OK).Answer(HttpStatusCode.Created, """{ "url": "https://polar.test/checkout/abc" }""");

        var result = await Polar.Provider(fake).CreateCheckoutAsync(Checkout(), Ct);

        result.Value!.Url.Should().Be(new Uri("https://polar.test/checkout/abc"));
        result.Value.SettledByHand.Should().BeFalse();
        fake.Requests.Should().HaveCount(2);

        var customer = fake.Requests[0];
        customer.Method.Should().Be(HttpMethod.Patch);
        customer.Uri.Should().Be(new Uri("https://polar.test/v1/customers/external/acct-42"));
        customer.Authorization.Should().Be("Bearer polar_oat_test");
        customer.Version.Should().Be(PolarOptions.DefaultApiVersion);

        var checkout = fake.Requests[1];
        checkout.Method.Should().Be(HttpMethod.Post);
        checkout.Uri.AbsolutePath.Should().Be("/v1/checkouts/");
        var body = checkout.Json;
        body.GetProperty("products")[0].GetString().Should().Be("prod_1");
        body.GetProperty("currency").GetString().Should().Be("usd");
        body.GetProperty("external_customer_id").GetString().Should().Be(Polar.SubscriberId);
        body.GetProperty("customer_email").GetString().Should().Be("billing@example.com");
        body.GetProperty("discount_id").GetString().Should().Be("disc_1");
        body.GetProperty("allow_trial").GetBoolean().Should().BeFalse();
        body.GetProperty("allow_discount_codes").GetBoolean().Should().BeFalse();
        body.GetProperty("is_business_customer").GetBoolean().Should().BeFalse();
        body.GetProperty("metadata").GetProperty("subscriber_id").GetString().Should().Be(Polar.SubscriberId);
        body.GetProperty("metadata").GetProperty("price_id").GetString().Should().Be(Polar.PriceId.ToString());
        body.GetProperty("metadata").GetProperty("subscription_id").GetString().Should().Be(Polar.SubscriptionId.ToString());
        body.GetProperty("customer_metadata").GetProperty("subscriber_id").GetString().Should().Be(Polar.SubscriberId);
    }

    [Fact]
    public async Task A_new_subscriber_has_no_customer_yet_and_still_checks_out()
    {
        var fake = new FakePolar().Answer(HttpStatusCode.NotFound).Answer(HttpStatusCode.Created, """{ "url": "https://polar.test/checkout/new" }""");

        (await Polar.Provider(fake).CreateCheckoutAsync(Checkout(), Ct)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task A_one_off_checkout_stamps_its_purchase()
    {
        var fake = new FakePolar().Answer(HttpStatusCode.OK).Answer(HttpStatusCode.Created, """{ "url": "https://polar.test/checkout/once" }""");
        var request = new OneOffCheckoutRequest(Polar.SubscriberId, Polar.PurchaseId, Polar.PriceId, "prod_2", "EUR", "Acme Ltd", null, new Uri("https://app.example.com/"));

        var result = await Polar.Provider(fake, Polar.Options(o => o.BusinessCustomers = true)).CreateOneOffCheckoutAsync(request, Ct);

        result.IsSuccess.Should().BeTrue();
        var body = fake.Requests[1].Json;
        body.GetProperty("metadata").GetProperty("purchase_id").GetString().Should().Be(Polar.PurchaseId.ToString());
        body.GetProperty("is_business_customer").GetBoolean().Should().BeTrue();
        body.TryGetProperty("customer_email", out _).Should().BeFalse();
        body.TryGetProperty("discount_id", out _).Should().BeFalse();
    }

    [Fact]
    public async Task A_refused_checkout_names_the_refused_fields_and_never_a_secret()
    {
        var fake = new FakePolar().Answer(HttpStatusCode.OK).Answer(HttpStatusCode.UnprocessableEntity, """
            { "detail": [
                { "loc": ["body", "customer_email"], "msg": "value is not a valid email address", "type": "value_error" },
                { "loc": ["body", "customer_email"], "msg": "value is not a valid email address", "type": "value_error" },
                { "loc": ["body"], "msg": "token polar_oat_abcdef123 is wrong", "type": "x" } ] }
            """);

        var error = (await Polar.Provider(fake).CreateCheckoutAsync(Checkout(), Ct)).Error!;

        error.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        error.FieldErrors!["customer_email"].Should().Equal("value is not a valid email address");
        error.Message.Should().NotContain("polar_oat_abcdef123").And.Contain("<redacted>");
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, SubscriptionErrorCodes.ProviderSetup)]
    [InlineData(HttpStatusCode.Forbidden, SubscriptionErrorCodes.ProviderSetup)]
    [InlineData(HttpStatusCode.NotFound, SubscriptionErrorCodes.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests, SubscriptionErrorCodes.ProviderUnavailable)]
    [InlineData(HttpStatusCode.InternalServerError, SubscriptionErrorCodes.ProviderUnavailable)]
    [InlineData(HttpStatusCode.BadGateway, SubscriptionErrorCodes.ProviderUnavailable)]
    [InlineData(HttpStatusCode.BadRequest, SubscriptionErrorCodes.Validation)]
    public async Task Answers_map_to_errors_the_caller_can_act_on(HttpStatusCode status, string code)
    {
        var fake = new FakePolar().Answer(status);

        (await Polar.Provider(fake).GetSubscriptionAsync("sub_1", Ct)).Error!.Code.Should().Be(code);
    }

    [Fact]
    public async Task An_unreachable_Polar_is_unavailable_not_an_exception()
    {
        var fake = new FakePolar().Throw(new HttpRequestException("connection refused"));

        (await Polar.Provider(fake).GetSubscriptionAsync("sub_1", Ct)).Error!.Code.Should().Be(SubscriptionErrorCodes.ProviderUnavailable);
    }

    [Fact]
    public async Task A_subscribers_subscriptions_are_listed_by_external_customer_id_across_pages()
    {
        var fake = new FakePolar()
            .Answer(HttpStatusCode.OK, $$"""{ "items": [ {{Polar.SubscriptionJson()}} ], "pagination": { "total_count": 2, "max_page": 2 } }""")
            .Answer(HttpStatusCode.OK, $$"""{ "items": [ {{Polar.SubscriptionJson(status: "canceled", endedAt: "2026-12-20T00:00:00Z")}} ], "pagination": { "total_count": 2, "max_page": 2 } }""");

        var listed = await Polar.Provider(fake).ListCustomerSubscriptionsAsync("acct 42", Ct);

        listed.Value.Should().HaveCount(2);
        listed.Value![1].Ended.Should().BeTrue();
        fake.Requests.Select(r => r.Uri.PathAndQuery).Should().Equal(
            "/v1/subscriptions/?external_customer_id=acct%2042&limit=100&page=1",
            "/v1/subscriptions/?external_customer_id=acct%2042&limit=100&page=2");
    }

    [Fact]
    public async Task A_checkout_lets_the_buyer_choose_seats_within_the_bounds()
    {
        var fake = new FakePolar().Answer(HttpStatusCode.OK).Answer(HttpStatusCode.Created, """{ "url": "https://polar.test/checkout/seats" }""");

        var result = await Polar.Provider(fake).CreateCheckoutAsync(Checkout() with { Quantity = 3, MinQuantity = 2, MaxQuantity = 10 }, Ct);

        result.IsSuccess.Should().BeTrue();
        var body = fake.Requests[1].Json;
        body.GetProperty("seats").GetInt32().Should().Be(3);
        body.GetProperty("min_seats").GetInt32().Should().Be(2);
        body.GetProperty("max_seats").GetInt32().Should().Be(10);
    }

    [Theory]
    [InlineData(null, 5, 2)]
    [InlineData(1, 2, 10)]
    [InlineData(11, 2, 10)]
    [InlineData(null, 0, null)]
    public async Task Seat_bounds_that_cannot_hold_are_refused_before_any_call(int? seats, int? fewest, int? most)
    {
        var fake = new FakePolar();

        var result = await Polar.Provider(fake).CreateCheckoutAsync(Checkout() with { Quantity = seats, MinQuantity = fewest, MaxQuantity = most }, Ct);

        result.Error!.Code.Should().Be(SubscriptionErrorCodes.Validation);
        fake.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task A_discount_is_set_on_a_running_subscription_and_removed_with_null()
    {
        var fake = new FakePolar()
            .Answer(HttpStatusCode.OK, Polar.SubscriptionJson(extra: "\n  \"discount_id\": \"disc_9\","))
            .Answer(HttpStatusCode.OK, Polar.SubscriptionJson());
        var provider = Polar.Provider(fake);

        var set = await provider.SetSubscriptionDiscountAsync("sub_1", "disc_9", Ct);
        var removed = await provider.SetSubscriptionDiscountAsync("sub_1", null, Ct);

        set.Value!.ProviderDiscountId.Should().Be("disc_9");
        removed.Value!.ProviderDiscountId.Should().BeNull();
        fake.Requests.Should().AllSatisfy(r =>
        {
            r.Method.Should().Be(HttpMethod.Patch);
            r.Uri.AbsolutePath.Should().Be("/v1/subscriptions/sub_1");
        });
        fake.Requests[0].Json.GetProperty("discount_id").GetString().Should().Be("disc_9");
        fake.Requests[1].Json.GetProperty("discount_id").ValueKind.Should().Be(System.Text.Json.JsonValueKind.Null);
    }

    [Fact]
    public async Task A_blank_discount_id_is_refused_rather_than_read_as_removal()
    {
        var fake = new FakePolar();

        (await Polar.Provider(fake).SetSubscriptionDiscountAsync("sub_1", " ", Ct)).Error!.Code.Should().Be(SubscriptionErrorCodes.Validation);
        fake.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task A_second_subscription_is_refused_when_the_organization_allows_one_per_customer()
    {
        var fake = new FakePolar()
            .Answer(HttpStatusCode.OK, $$"""{ "items": [ {{Polar.SubscriptionJson()}} ], "pagination": { "total_count": 1, "max_page": 1 } }""")
            .Answer(HttpStatusCode.OK, """{ "items": [ { "id": "org_1", "subscription_settings": { "allow_multiple_subscriptions": false } } ], "pagination": { "total_count": 1, "max_page": 1 } }""");

        var result = await Polar.Provider(fake, Polar.Options(o => o.CheckMultipleSubscriptions = true)).CreateCheckoutAsync(Checkout(), Ct);

        result.Error!.Code.Should().Be(SubscriptionErrorCodes.ProviderSetup);
        result.Error.Message.Should().Contain("Allow multiple subscriptions");
        fake.Requests.Select(r => r.Uri.AbsolutePath).Should().Equal("/v1/subscriptions/", "/v1/organizations/");
    }

    [Fact]
    public async Task A_second_subscription_checks_out_when_the_organization_allows_several()
    {
        var fake = new FakePolar()
            .Answer(HttpStatusCode.OK, $$"""{ "items": [ {{Polar.SubscriptionJson()}} ], "pagination": { "total_count": 1, "max_page": 1 } }""")
            .Answer(HttpStatusCode.OK, """{ "items": [ { "id": "org_1", "subscription_settings": { "allow_multiple_subscriptions": true } } ], "pagination": { "total_count": 1, "max_page": 1 } }""")
            .Answer(HttpStatusCode.OK)
            .Answer(HttpStatusCode.Created, """{ "url": "https://polar.test/checkout/second" }""");

        var result = await Polar.Provider(fake, Polar.Options(o => o.CheckMultipleSubscriptions = true)).CreateCheckoutAsync(Checkout(), Ct);

        result.IsSuccess.Should().BeTrue();
        fake.Requests.Select(r => r.Uri.AbsolutePath).Should().Equal("/v1/subscriptions/", "/v1/organizations/", "/v1/customers/external/acct-42", "/v1/checkouts/");
    }

    [Theory]
    [InlineData("paused")]
    [InlineData("unpaid")]
    [InlineData("incomplete")]
    public async Task A_subscription_polar_does_not_bill_does_not_count_as_a_first_one(string status)
    {
        var fake = new FakePolar()
            .Answer(HttpStatusCode.OK, $$"""{ "items": [ {{Polar.SubscriptionJson(status: status)}} ], "pagination": { "total_count": 1, "max_page": 1 } }""")
            .Answer(HttpStatusCode.OK)
            .Answer(HttpStatusCode.Created, """{ "url": "https://polar.test/checkout/again" }""");

        var result = await Polar.Provider(fake, Polar.Options(o => o.CheckMultipleSubscriptions = true)).CreateCheckoutAsync(Checkout(), Ct);

        result.IsSuccess.Should().BeTrue();
        fake.Requests.Select(r => r.Uri.AbsolutePath).Should().NotContain("/v1/organizations/");
    }

    [Fact]
    public async Task A_subscriber_whose_subscriptions_all_ended_checks_out_without_reading_the_organization()
    {
        var fake = new FakePolar()
            .Answer(HttpStatusCode.OK, $$"""{ "items": [ {{Polar.SubscriptionJson(status: "canceled", endedAt: "2026-12-20T00:00:00Z")}} ], "pagination": { "total_count": 1, "max_page": 1 } }""")
            .Answer(HttpStatusCode.OK)
            .Answer(HttpStatusCode.Created, """{ "url": "https://polar.test/checkout/again" }""");

        var result = await Polar.Provider(fake, Polar.Options(o => o.CheckMultipleSubscriptions = true)).CreateCheckoutAsync(Checkout(), Ct);

        result.IsSuccess.Should().BeTrue();
        fake.Requests.Select(r => r.Uri.AbsolutePath).Should().NotContain("/v1/organizations/");
    }

    [Fact]
    public async Task Reading_the_organization_without_its_scope_is_a_setup_error()
    {
        var fake = new FakePolar()
            .Answer(HttpStatusCode.OK, $$"""{ "items": [ {{Polar.SubscriptionJson()}} ], "pagination": { "total_count": 1, "max_page": 1 } }""")
            .Answer(HttpStatusCode.Forbidden);

        var result = await Polar.Provider(fake, Polar.Options(o => o.CheckMultipleSubscriptions = true)).CreateCheckoutAsync(Checkout(), Ct);

        result.Error!.Code.Should().Be(SubscriptionErrorCodes.ProviderSetup);
        result.Error.Message.Should().Contain("organizations:read");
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
        var fake = new FakePolar().Throw(refusal);

        (await Polar.Provider(fake).GetSubscriptionAsync("sub_1", Ct)).Error!.Code.Should().Be(SubscriptionErrorCodes.ProviderUnavailable);
    }

    [Fact]
    public async Task A_slow_Polar_is_cut_off_at_the_call_timeout()
    {
        var provider = new PolarPaymentProvider(
            new HttpClient(new SlowHandler()),
            new StaticOptions(Polar.Options(o => o.CallTimeout = TimeSpan.FromMilliseconds(50))),
            new FixedClock(Polar.Now),
            NullLogger<PolarPaymentProvider>.Instance);

        (await provider.GetSubscriptionAsync("sub_1", Ct)).Error!.Code.Should().Be(SubscriptionErrorCodes.ProviderUnavailable);
    }

    [Fact]
    public async Task The_callers_own_cancellation_is_not_swallowed()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var provider = new PolarPaymentProvider(new HttpClient(new SlowHandler()), new StaticOptions(Polar.Options()), new FixedClock(Polar.Now), NullLogger<PolarPaymentProvider>.Instance);

        var call = () => provider.GetSubscriptionAsync("sub_1", cancelled.Token);

        await call.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Without_a_token_nothing_is_sent()
    {
        var fake = new FakePolar();

        var result = await Polar.Provider(fake, Polar.Options(o => o.AccessToken = " ")).CreateCheckoutAsync(Checkout(), Ct);

        result.Error!.Code.Should().Be(SubscriptionErrorCodes.ProviderSetup);
        fake.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task A_subscription_is_read_back_by_id()
    {
        var fake = new FakePolar().Answer(HttpStatusCode.OK, Polar.SubscriptionJson("past_due"));

        var state = (await Polar.Provider(fake).GetSubscriptionAsync("sub/1", Ct)).Value!;

        state.Status.Should().Be(ProviderStatus.PastDue);
        state.SubscriberId.Should().Be(Polar.SubscriberId);
        fake.Requests[0].Uri.AbsoluteUri.Should().Be("https://polar.test/v1/subscriptions/sub%2F1");
    }

    [Fact]
    public async Task An_unreadable_success_body_is_unavailable()
    {
        var fake = new FakePolar().Answer(HttpStatusCode.OK, "<html>maintenance</html>");

        (await Polar.Provider(fake).GetSubscriptionAsync("sub_1", Ct)).Error!.Code.Should().Be(SubscriptionErrorCodes.ProviderUnavailable);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancel_at_period_end_is_set_and_cleared(bool cancel)
    {
        var fake = new FakePolar().Answer(HttpStatusCode.OK, Polar.SubscriptionJson(cancelAtPeriodEnd: cancel));

        (await Polar.Provider(fake).SetCancelAtPeriodEndAsync("sub_1", cancel, Ct)).Should().BeNull();
        fake.Requests[0].Method.Should().Be(HttpMethod.Patch);
        fake.Requests[0].Json.GetProperty("cancel_at_period_end").GetBoolean().Should().Be(cancel);
    }

    [Fact]
    public async Task The_portal_link_opens_a_customer_session()
    {
        var fake = new FakePolar().Answer(HttpStatusCode.Created, """{ "customer_portal_url": "https://polar.test/portal/xyz" }""");

        var link = await Polar.Provider(fake).GetPortalLinkAsync(new PaymentPortalRequest(Polar.SubscriberId, new Uri("https://app.example.com/")), Ct);

        link.Value.Should().Be(new Uri("https://polar.test/portal/xyz"));
        fake.Requests[0].Json.GetProperty("external_customer_id").GetString().Should().Be(Polar.SubscriberId);
    }

    [Theory]
    [InlineData("12.34", "USD", 1234)]
    [InlineData("1500", "JPY", 1500)]
    [InlineData("1.005", "KWD", 1005)]
    public async Task A_refund_is_sent_in_minor_units(string amount, string currency, long minor)
    {
        var fake = new FakePolar().Answer(HttpStatusCode.Created, """{ "id": "re_1", "status": "pending" }""");
        var request = new ProviderRefundRequest("ord_1", decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), currency, "Goodwill");

        var refund = (await Polar.Provider(fake).RefundAsync(request, Ct)).Value!;

        refund.Should().Be(new ProviderRefund("re_1", RefundStatus.Pending));
        var body = fake.Requests[0].Json;
        body.GetProperty("amount").GetInt64().Should().Be(minor);
        body.GetProperty("order_id").GetString().Should().Be("ord_1");
        body.GetProperty("comment").GetString().Should().Be("Goodwill");
    }

    [Fact]
    public async Task A_refund_of_a_fully_refunded_order_is_a_conflict()
    {
        var fake = new FakePolar().Answer(HttpStatusCode.Forbidden);

        (await Polar.Provider(fake).RefundAsync(new ProviderRefundRequest("ord_1", 5m, "USD", "x"), Ct)).Error!.Code.Should().Be(SubscriptionErrorCodes.Conflict);
    }

    [Fact]
    public async Task A_non_positive_refund_is_refused_before_any_call()
    {
        var fake = new FakePolar();

        (await Polar.Provider(fake).RefundAsync(new ProviderRefundRequest("ord_1", 0m, "USD", "x"), Ct)).Error!.Code.Should().Be(SubscriptionErrorCodes.Validation);
        fake.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task A_product_read_without_the_scope_says_which_scope()
    {
        var fake = new FakePolar().Answer(HttpStatusCode.Forbidden);

        var error = (await Polar.Provider(fake).GetProductAsync("prod_1", Ct)).Error!;

        error.Code.Should().Be(SubscriptionErrorCodes.ProviderSetup);
        error.Message.Should().Contain("products:read");
    }

    [Fact]
    public async Task A_deprecation_notice_does_not_fail_the_call()
    {
        var fake = new FakePolar().Answer(HttpStatusCode.OK, """{ "id": "prod_1", "is_recurring": false }""", ("Deprecation", "true"), ("Sunset", "Wed, 01 Sep 2027 00:00:00 GMT"));

        (await Polar.Provider(fake).GetProductAsync("prod_1", Ct)).Value!.Cycle.Should().Be("one-time");
    }

    [Fact]
    public async Task The_sandbox_and_a_custom_version_are_used_when_set()
    {
        var options = Polar.Options(o =>
        {
            o.BaseAddress = null;
            o.Sandbox = true;
            o.ApiVersion = "2027-01";
        });
        var fake = new FakePolar().Answer(HttpStatusCode.OK, Polar.SubscriptionJson());

        await Polar.Provider(fake, options).GetSubscriptionAsync("sub_1", Ct);

        fake.Requests[0].Uri.Host.Should().Be("sandbox-api.polar.sh");
        fake.Requests[0].Version.Should().Be("2027-01");
    }

    [Fact]
    public void The_provider_registers_for_the_registry()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddPolarPayments(o => o.AccessToken = "polar_oat_test");
        using var provider = services.BuildServiceProvider();

        var registry = new PaymentProviderRegistry(provider.GetServices<IPaymentProvider>());

        registry.Names.Should().Equal(PolarOptions.ProviderName);
        registry.Resolve<IPaymentRefunds>(PolarOptions.ProviderName).Value.Should().BeOfType<PolarPaymentProvider>();
    }

    [Fact]
    public void A_subscription_bound_with_the_shared_provider_name_resolves_to_polar()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddPolarPayments(o => o.AccessToken = "polar_oat_test");
        using var provider = services.BuildServiceProvider();
        var registry = new PaymentProviderRegistry(provider.GetServices<IPaymentProvider>());
        var subscription = new Subscription("org-1", Guid.NewGuid(), Guid.NewGuid());
        subscription.BindProvider(PaymentProviders.Polar, "cus_1", "sub_1").Should().BeNull();

        PolarOptions.ProviderName.Should().Be(PaymentProviders.Polar);
        registry.Resolve<IPaymentSubscriptionControl>(subscription).Value.Should().BeOfType<PolarPaymentProvider>();
        registry.ResolveCheckout(subscription).Value.Should().BeOfType<PolarPaymentProvider>();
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
