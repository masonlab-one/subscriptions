using System.Text;
using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Stripe.Tests;

public sealed class WebhookTests
{
    private static readonly string Body = Stripe.Event("customer.subscription.updated", Stripe.SubscriptionJson());

    private static PaymentWebhookDelivery Delivery(Dictionary<string, string> headers, string? body = null) =>
        new(headers, Encoding.UTF8.GetBytes(body ?? Body));

    [Fact]
    public void A_signed_delivery_is_accepted_whatever_the_header_case()
    {
        var envelope = Stripe.Provider(new FakeStripe()).VerifyWebhook(Delivery(Stripe.SignedHeaders(Stripe.Secret, Body, headerName: "stripe-signature")));

        envelope.Value.Should().Be(new PaymentWebhookEnvelope("evt_1", "customer.subscription.updated", Body));
    }

    [Fact]
    public void The_previous_secret_still_verifies_during_a_roll()
    {
        var options = Stripe.Options(o =>
        {
            o.WebhookSecret = "whsec_new";
            o.PreviousWebhookSecret = Stripe.Secret;
        });

        Stripe.Provider(new FakeStripe(), options).VerifyWebhook(Delivery(Stripe.SignedHeaders(Stripe.Secret, Body))).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Forged_stale_or_unsigned_deliveries_are_refused_alike()
    {
        var provider = Stripe.Provider(new FakeStripe());
        Dictionary<string, string>[] refused =
        [
            Stripe.SignedHeaders("whsec_other", Body),
            Stripe.SignedHeaders(Stripe.Secret, Body, at: Stripe.Now.AddMinutes(-6)),
            Stripe.SignedHeaders(Stripe.Secret, Body, at: Stripe.Now.AddMinutes(6)),
            new() { ["Stripe-Signature"] = "t=1,v0=abc" },
            [],
        ];

        foreach (var headers in refused)
        {
            provider.VerifyWebhook(Delivery(headers)).Error!.Code.Should().Be(SubscriptionErrorCodes.Unauthorized);
        }

        var tampered = Body.Replace("active", "canceled", StringComparison.Ordinal);
        provider.VerifyWebhook(Delivery(Stripe.SignedHeaders(Stripe.Secret, Body), tampered)).Error!.Code.Should().Be(SubscriptionErrorCodes.Unauthorized);
    }

    [Fact]
    public void Without_a_secret_nothing_verifies()
    {
        var provider = Stripe.Provider(new FakeStripe(), Stripe.Options(o => o.WebhookSecret = null));

        provider.VerifyWebhook(Delivery(Stripe.SignedHeaders(Stripe.Secret, Body))).Error!.Code.Should().Be(SubscriptionErrorCodes.Unauthorized);
    }

    [Fact]
    public void A_signed_body_that_is_not_an_event_is_refused()
    {
        const string body = """{ "hello": "world" }""";

        Stripe.Provider(new FakeStripe()).VerifyWebhook(Delivery(Stripe.SignedHeaders(Stripe.Secret, body), body))
            .Error!.Code.Should().Be(SubscriptionErrorCodes.Validation);
    }
}
