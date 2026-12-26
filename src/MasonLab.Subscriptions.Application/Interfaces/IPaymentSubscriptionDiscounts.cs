using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Interfaces;

/// <summary>
/// A provider that can set or remove the discount on a running subscription, such as a retention offer. The provider
/// bills it from its next invoice; the order it reports then carries the amount and the discount's id.
/// </summary>
public interface IPaymentSubscriptionDiscounts : IPaymentProvider
{
    /// <summary>Sets the provider's discount on a running subscription, or removes it.</summary>
    /// <param name="providerSubscriptionId">The provider's subscription id.</param>
    /// <param name="providerDiscountId">The provider's discount id; null removes the discount.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The subscription as the provider reports it after the change, or the refusal.</returns>
    Task<Result<ProviderSubscriptionState>> SetSubscriptionDiscountAsync(
        string providerSubscriptionId, string? providerDiscountId, CancellationToken cancellationToken = default);
}
