using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Interfaces;

/// <summary>
/// A provider that wants to hear when an event was applied, such as an app store that needs a purchase acknowledged.
/// Implemented next to <see cref="IPaymentEventReceiver"/>; the Hosting package calls it after the event's changes are
/// saved and before the delivery is marked processed.
/// </summary>
public interface IPaymentEventConfirmation : IPaymentProvider
{
    /// <summary>Confirms an applied event with the provider. Called again if it fails, so it must be safe to repeat.</summary>
    /// <param name="facts">What the applied event carried.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Null when confirmed, or the refusal (<c>ProviderUnavailable</c> is retried).</returns>
    Task<SubscriptionError?> ConfirmAsync(PaymentEventFacts facts, CancellationToken cancellationToken = default);
}
