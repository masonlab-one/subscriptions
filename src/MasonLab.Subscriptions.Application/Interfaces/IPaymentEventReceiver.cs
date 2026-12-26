using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Interfaces;

/// <summary>
/// A provider that reports by webhook: it verifies a delivery, reads an event into this library's terms and reads the
/// subscription an event names, since events are best applied from a fresh read.
/// </summary>
public interface IPaymentEventReceiver : IPaymentProvider
{
    /// <summary>Checks a delivery's signature: the verified event, or <see cref="SubscriptionErrorCodes.Unauthorized"/>.</summary>
    /// <param name="delivery">The delivery as received.</param>
    /// <returns>The verified envelope, or the refusal.</returns>
    Result<PaymentWebhookEnvelope> VerifyWebhook(PaymentWebhookDelivery delivery);

    /// <summary>Reads a verified event into this library's terms.</summary>
    /// <param name="envelope">The verified event.</param>
    /// <returns>What it carries, or the refusal.</returns>
    Result<PaymentEventFacts> MapEvent(PaymentWebhookEnvelope envelope);

    /// <summary>
    /// Checks a delivery's signature when that needs a call, such as fetching the signer's current keys. Call this one;
    /// by default it runs <see cref="VerifyWebhook"/>, so only a provider that must call out overrides it.
    /// </summary>
    /// <param name="delivery">The delivery as received.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The verified envelope, or the refusal (<c>ProviderUnavailable</c> when the keys could not be read).</returns>
    ValueTask<Result<PaymentWebhookEnvelope>> VerifyWebhookAsync(PaymentWebhookDelivery delivery, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(VerifyWebhook(delivery));

    /// <summary>
    /// Reads a verified event when that needs a call, such as an event that carries only a purchase token. Call this
    /// one; by default it runs <see cref="MapEvent"/>, so only a provider that must call out overrides it.
    /// </summary>
    /// <param name="envelope">The verified event.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>What it carries, or the refusal (<c>ProviderUnavailable</c> is retried).</returns>
    ValueTask<Result<PaymentEventFacts>> MapEventAsync(PaymentWebhookEnvelope envelope, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(MapEvent(envelope));

    /// <summary>The subscription as the provider holds it now.</summary>
    /// <param name="providerSubscriptionId">The provider's subscription id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Its state, or the refusal.</returns>
    Task<Result<ProviderSubscriptionState>> GetSubscriptionAsync(string providerSubscriptionId, CancellationToken cancellationToken = default);
}
