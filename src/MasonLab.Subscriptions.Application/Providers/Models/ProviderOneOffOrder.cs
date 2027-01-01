namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>A paid one-off order: the purchase its checkout named and what it charged before tax.</summary>
/// <param name="OrderId">The provider's order id: the payment's reference.</param>
/// <param name="PurchaseId">The purchase the checkout named.</param>
/// <param name="SubscriberId">The subscriber the checkout named, or null.</param>
/// <param name="NetAmountMinor">The amount before tax, in the currency's minor units.</param>
/// <param name="Currency">The ISO 4217 currency, upper case.</param>
/// <param name="PaidAt">When it was paid (UTC).</param>
public sealed record ProviderOneOffOrder(
    string OrderId,
    Guid PurchaseId,
    string? SubscriberId,
    long NetAmountMinor,
    string Currency,
    DateTime PaidAt)
{
    /// <summary>The discount the provider took off, in the currency's minor units; zero when none.</summary>
    public long DiscountAmountMinor { get; init; }

    /// <summary>The provider's price (or product) id the order sold, as your price lists it, or null when the provider does not say.</summary>
    public string? ProductId { get; init; }

    /// <summary>The units the order sold, or null when the provider does not say.</summary>
    public int? Quantity { get; init; }
}
