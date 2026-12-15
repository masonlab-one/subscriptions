using System.Text;
using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Polar.Tests;

public sealed class WebhookTests
{
    private static readonly string Body = Polar.Event("subscription.updated", Polar.SubscriptionJson());

    private static Result<PaymentWebhookEnvelope> Verify(Dictionary<string, string> headers, string body, PolarOptions? options = null) =>
        Polar.Provider(new FakePolar(), options).VerifyWebhook(new PaymentWebhookDelivery(headers, Encoding.UTF8.GetBytes(body)));

    [Fact]
    public void A_signed_fresh_delivery_verifies_into_an_envelope()
    {
        var result = Verify(Polar.SignedHeaders(Polar.KeyBytes, Body), Body);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ProviderEventId.Should().Be("msg_1");
        result.Value.EventType.Should().Be("subscription.updated");
        result.Value.Payload.Should().Be(Body);
    }

    [Fact]
    public void Header_names_match_in_any_case()
    {
        var headers = Polar.SignedHeaders(Polar.KeyBytes, Body).ToDictionary(p => p.Key.ToUpperInvariant(), p => p.Value);

        Verify(headers, Body).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void A_changed_body_is_refused()
    {
        var result = Verify(Polar.SignedHeaders(Polar.KeyBytes, Body), Body.Replace("active", "canceled", StringComparison.Ordinal));

        result.Error!.Code.Should().Be(SubscriptionErrorCodes.Unauthorized);
    }

    [Theory]
    [InlineData(-301)]
    [InlineData(301)]
    public void A_timestamp_outside_the_tolerance_is_refused_as_a_replay(int seconds)
    {
        var result = Verify(Polar.SignedHeaders(Polar.KeyBytes, Body, at: Polar.Now.AddSeconds(seconds)), Body);

        result.Error!.Code.Should().Be(SubscriptionErrorCodes.Unauthorized);
    }

    [Fact]
    public void Without_a_configured_secret_nothing_verifies()
    {
        var result = Verify(Polar.SignedHeaders(Polar.KeyBytes, Body), Body, Polar.Options(o => o.WebhookSecret = null));

        result.Error!.Code.Should().Be(SubscriptionErrorCodes.Unauthorized);
    }

    [Fact]
    public void The_previous_secret_still_verifies_during_a_rotation()
    {
        var newKey = Encoding.UTF8.GetBytes("the-next-signing-key-after-rotation");
        var options = Polar.Options(o =>
        {
            o.WebhookSecret = "whsec_" + Convert.ToBase64String(newKey);
            o.PreviousWebhookSecret = Polar.Secret;
        });

        Verify(Polar.SignedHeaders(Polar.KeyBytes, Body), Body, options).IsSuccess.Should().BeTrue();
        Verify(Polar.SignedHeaders(newKey, Body), Body, options).IsSuccess.Should().BeTrue();
        Verify(Polar.SignedHeaders(newKey, Body), Body, Polar.Options()).IsSuccess.Should().BeFalse();
    }

    [Fact]
    public void A_secret_made_before_the_scheme_change_signs_with_its_whole_bytes()
    {
        const string legacy = "whsec_legacy-secret-value";
        var options = Polar.Options(o =>
        {
            o.WebhookSecret = legacy;
            o.WebhookSecretCreatedAt = PolarOptions.StandardWebhooksSecretsSince.AddDays(-30);
        });

        Verify(Polar.SignedHeaders(Encoding.UTF8.GetBytes(legacy), Body), Body, options).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Any_of_several_signatures_may_match()
    {
        var headers = Polar.SignedHeaders(Polar.KeyBytes, Body);
        headers[PolarWebhookVerifier.SignatureHeader] = "v1,AAAA " + headers[PolarWebhookVerifier.SignatureHeader];

        Verify(headers, Body).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Missing_headers_are_refused()
    {
        var headers = Polar.SignedHeaders(Polar.KeyBytes, Body);
        headers.Remove(PolarWebhookVerifier.IdHeader);

        Verify(headers, Body).Error!.Code.Should().Be(SubscriptionErrorCodes.Unauthorized);
    }

    [Fact]
    public void A_signed_body_that_is_not_an_event_is_a_validation_error()
    {
        const string body = """{"hello":"world"}""";

        Verify(Polar.SignedHeaders(Polar.KeyBytes, body), body).Error!.Code.Should().Be(SubscriptionErrorCodes.Validation);
    }
}
