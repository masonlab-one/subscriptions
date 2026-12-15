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

    /// <summary>The subscription as the provider holds it now.</summary>
    /// <param name="providerSubscriptionId">The provider's subscription id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Its state, or the refusal.</returns>
    Task<Result<ProviderSubscriptionState>> GetSubscriptionAsync(string providerSubscriptionId, CancellationToken cancellationToken = default);
}
