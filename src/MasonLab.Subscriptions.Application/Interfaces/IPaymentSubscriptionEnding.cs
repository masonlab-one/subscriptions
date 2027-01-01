using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Interfaces;

/// <summary>
/// A provider that can end a running subscription for good, for example before you delete the subscriber's account.
/// To cancel at the period end, with a way back, use <see cref="IPaymentSubscriptionControl"/>.
/// </summary>
public interface IPaymentSubscriptionEnding : IPaymentProvider
{
    /// <summary>
    /// Whether <see cref="EndAsync"/> can end this subscription; ask before you offer it. True promises only that the
    /// provider has a way to: the provider may still refuse the call itself, and need not know the id.
    /// </summary>
    /// <param name="providerSubscriptionId">The provider's subscription id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>True when it can be ended, false when it cannot, or the refusal when that could not be read.</returns>
    Task<Result<bool>> CanEndAsync(string providerSubscriptionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Ends the subscription at the provider. On success no renewal is charged, a failed payment is not retried, and the
    /// subscriber cannot switch the subscription back on. Nothing is refunded. Safe to call again: a subscription that
    /// has already ended is a success with the date it ended.
    /// </summary>
    /// <remarks>
    /// Two charges can still follow a success: usage up to now on a usage-based price, when the provider bills it at the
    /// end, and a payment the provider was already taking. A subscription set to cancel at the period end has not
    /// ended: an implementation ends it, and never withdraws that cancellation on the way.
    /// </remarks>
    /// <param name="providerSubscriptionId">The provider's subscription id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>
    /// When access ends, or the refusal: <c>NotSupported</c> when this subscription cannot be ended through the provider,
    /// <c>NotFound</c> when the provider does not know it, <c>ProviderUnavailable</c> to call again. After any
    /// refusal, treat the subscription as still running.
    /// </returns>
    Task<Result<ProviderSubscriptionEnd>> EndAsync(string providerSubscriptionId, CancellationToken cancellationToken = default);
}
