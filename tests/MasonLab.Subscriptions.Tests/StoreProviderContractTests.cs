using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Tests;

/// <summary>What an app-store provider needs from the contract: long purchase tokens, and events read with a call.</summary>
public sealed class StoreProviderContractTests
{
    [Fact]
    public void A_purchase_token_up_to_the_limit_binds_and_a_longer_one_is_refused_before_any_save()
    {
        var subscription = new Subscription("org-1", Guid.NewGuid(), Guid.NewGuid());

        subscription.BindProvider("GooglePlay", "acct-1", new string('t', Subscription.MaxProviderIdLength)).Should().BeNull();
        subscription.BindProvider("GooglePlay", "acct-1", new string('t', Subscription.MaxProviderIdLength + 1))!.Code
            .Should().Be(SubscriptionErrorCodes.Validation);
        subscription.BindProvider("GooglePlay", new string('c', Subscription.MaxProviderIdLength + 1), "tok")!.Code
            .Should().Be(SubscriptionErrorCodes.Validation);
        subscription.ProviderSubscriptionId.Should().HaveLength(Subscription.MaxProviderIdLength);
    }

    [Fact]
    public void A_google_play_token_with_the_package_name_in_front_binds()
    {
        var subscription = new Subscription("org-1", Guid.NewGuid(), Guid.NewGuid());
        var token = "com.example.app.subscriptions:" + new string('t', 1021);

        token.Should().HaveLength(1051);
        subscription.BindProvider("GooglePlay", "acct-1", token).Should().BeNull();
        subscription.ProviderSubscriptionId.Should().Be(token);
    }

    [Fact]
    public async Task A_provider_that_verifies_and_reads_without_a_call_gets_the_async_versions_for_free()
    {
        IPaymentEventReceiver receiver = new SyncReceiver();
        var delivery = new PaymentWebhookDelivery(new Dictionary<string, string>(), "{}"u8.ToArray());

        var envelope = await receiver.VerifyWebhookAsync(delivery, TestContext.Current.CancellationToken);
        var facts = await receiver.MapEventAsync(envelope.Value!, TestContext.Current.CancellationToken);

        envelope.Value.Should().Be(new PaymentWebhookEnvelope("evt_1", "subscription.updated", "{}"));
        facts.Value!.ProviderSubscriptionId.Should().Be("sub_1");
    }

    private sealed class SyncReceiver : IPaymentEventReceiver
    {
        public string Name => "Sync";

        public Result<PaymentWebhookEnvelope> VerifyWebhook(PaymentWebhookDelivery delivery) =>
            Result.Success(new PaymentWebhookEnvelope("evt_1", "subscription.updated", "{}"));

        public Result<PaymentEventFacts> MapEvent(PaymentWebhookEnvelope envelope) =>
            Result.Success(new PaymentEventFacts(PaymentEventKind.Subscription, "sub_1", null));

        public Task<Result<ProviderSubscriptionState>> GetSubscriptionAsync(string providerSubscriptionId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
