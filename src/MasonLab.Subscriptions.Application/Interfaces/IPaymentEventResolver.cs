using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Interfaces;

/// <summary>
/// A provider whose events need a call back to it before they can be applied, such as a refund that names only the
/// payment and not the order it paid. Implemented next to <see cref="IPaymentEventReceiver"/>.
/// </summary>
public interface IPaymentEventResolver : IPaymentProvider
{
    /// <summary>Fills in what <see cref="IPaymentEventReceiver.MapEvent"/> could not read from the event alone.</summary>
    /// <param name="envelope">The verified event.</param>
    /// <param name="facts">What the event mapped to.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The completed facts, or the refusal (<c>ProviderUnavailable</c> is retried).</returns>
    Task<Result<PaymentEventFacts>> ResolveAsync(PaymentWebhookEnvelope envelope, PaymentEventFacts facts, CancellationToken cancellationToken = default);
}
