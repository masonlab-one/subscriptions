using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Interfaces;

/// <summary>
/// A provider that can list what one subscriber holds, so a subscription whose first payment's webhooks were all lost
/// can still be found: without its provider id, <see cref="IPaymentEventReceiver.GetSubscriptionAsync"/> cannot read it.
/// </summary>
public interface IPaymentCustomerSubscriptions : IPaymentProvider
{
    /// <summary>Every subscription the provider holds for <paramref name="subscriberId"/>, ended ones included.</summary>
    /// <param name="subscriberId">Your subscriber id, as the checkout stamped it.</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    /// <returns>Their states (empty when none), or the refusal.</returns>
    Task<Result<IReadOnlyList<ProviderSubscriptionState>>> ListCustomerSubscriptionsAsync(string subscriberId, CancellationToken cancellationToken = default);
}
