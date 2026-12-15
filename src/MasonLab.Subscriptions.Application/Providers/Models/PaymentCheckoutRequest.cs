namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>A subscription checkout, charged in the price's currency.</summary>
/// <param name="SubscriberId">The subscriber buying; stamped on the provider's customer and subscription.</param>
/// <param name="SubscriptionId">Your subscription the checkout pays for.</param>
/// <param name="PriceId">Your price sold.</param>
/// <param name="ProviderPriceId">The provider's product or price id linked to it.</param>
/// <param name="Currency">The price's ISO 4217 currency.</param>
/// <param name="CustomerName">The name the provider shows on the customer.</param>
/// <param name="CustomerEmail">The customer's email, prefilled when known.</param>
/// <param name="ReturnUrl">Where the provider sends the buyer after paying.</param>
public sealed record PaymentCheckoutRequest(
    string SubscriberId,
    Guid SubscriptionId,
    Guid PriceId,
    string ProviderPriceId,
    string Currency,
    string CustomerName,
    string? CustomerEmail,
    Uri ReturnUrl)
{
    /// <summary>The provider's discount to apply, such as an introductory offer's; null for none.</summary>
    public string? ProviderDiscountId { get; init; }
}
