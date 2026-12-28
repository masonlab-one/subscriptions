using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Interfaces;

/// <summary>
/// A provider that can read the products it sells, so a price link is checked before it is saved. A provider with no
/// hosted checkout (an app store, say) can answer it too.
/// </summary>
public interface IPaymentProducts : IPaymentProvider
{
    /// <summary>
    /// The product a provider price id names, as the provider sells it now; <see cref="SubscriptionErrorCodes.NotFound"/>
    /// when the provider has none.
    /// </summary>
    /// <param name="providerPriceId">The provider's product or price id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The product, or the refusal.</returns>
    Task<Result<ProviderProduct>> GetProductAsync(string providerPriceId, CancellationToken cancellationToken = default);
}
