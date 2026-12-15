using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Interfaces;

/// <summary>A provider that sells your prices through its hosted checkout.</summary>
public interface IPaymentCheckout : IPaymentProvider
{
    /// <summary>Opens a subscription checkout for <see cref="PaymentCheckoutRequest.PriceId"/>.</summary>
    /// <param name="request">What is bought, by whom.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Where the buyer pays, or the refusal.</returns>
    Task<Result<PaymentCheckout>> CreateCheckoutAsync(PaymentCheckoutRequest request, CancellationToken cancellationToken = default);

    /// <summary>Opens a one-off checkout; its paid order arrives as a <see cref="PaymentEventKind.OneOffOrderPaid"/> event.</summary>
    /// <param name="request">What is bought, by whom.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Where the buyer pays, or the refusal.</returns>
    Task<Result<PaymentCheckout>> CreateOneOffCheckoutAsync(OneOffCheckoutRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// The product a provider price id names, as the provider sells it now, so a link is checked before it is saved;
    /// <see cref="SubscriptionErrorCodes.NotFound"/> when the provider has none.
    /// </summary>
    /// <param name="providerPriceId">The provider's product or price id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The product, or the refusal.</returns>
    Task<Result<ProviderProduct>> GetProductAsync(string providerPriceId, CancellationToken cancellationToken = default);
}
