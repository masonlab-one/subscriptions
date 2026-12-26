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

    /// <summary>The units bought on a per-unit (seat) price, or null for one.</summary>
    public int? Quantity { get; init; }

    /// <summary>
    /// The fewest units the buyer may choose on the provider's checkout page, on a per-unit (seat) price; null leaves
    /// it to the provider. Setting it, or <see cref="MaxQuantity"/>, lets the buyer change the units there.
    /// </summary>
    public int? MinQuantity { get; init; }

    /// <summary>The most units the buyer may choose on the provider's checkout page, on a per-unit (seat) price; null leaves it to the provider.</summary>
    public int? MaxQuantity { get; init; }

    /// <summary>
    /// A key the provider uses to run a repeated call only once, such as your request's id; null lets the connector make
    /// one per call.
    /// </summary>
    public string? IdempotencyKey { get; init; }
}
