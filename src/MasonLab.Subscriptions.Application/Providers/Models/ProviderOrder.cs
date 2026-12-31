namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>
/// A paid subscription order: the amount before tax in minor units, as charged, with what explains a lower amount.
/// </summary>
/// <param name="OrderId">The provider's order id: the payment's reference.</param>
/// <param name="SubscriptionId">The provider subscription it bills.</param>
/// <param name="CustomerId">The provider's customer id.</param>
/// <param name="SubscriberId">The subscriber the checkout named, or null.</param>
/// <param name="NetAmountMinor">The amount before tax, in the currency's minor units.</param>
/// <param name="Currency">The ISO 4217 currency, upper case.</param>
/// <param name="PaidAt">When it was paid (UTC).</param>
/// <param name="PeriodStart">The start of the period it bills (UTC).</param>
/// <param name="PeriodEnd">The end of the period it bills (UTC).</param>
public sealed record ProviderOrder(
    string OrderId,
    string SubscriptionId,
    string CustomerId,
    string? SubscriberId,
    long NetAmountMinor,
    string Currency,
    DateTime PaidAt,
    DateTime PeriodStart,
    DateTime PeriodEnd)
{
    /// <summary>What the provider's discount took off, in minor units.</summary>
    public long DiscountAmountMinor { get; init; }

    /// <summary>The provider's discount behind <see cref="DiscountAmountMinor"/>, or null for none or when the provider does not say.</summary>
    public string? ProviderDiscountId { get; init; }

    /// <summary>The units (seats) the order bills on a per-unit price, or null when the provider does not say.</summary>
    public int? Quantity { get; init; }

    /// <summary>The order bills a mid-period change at the provider, so it charges part of a period.</summary>
    public bool IsProrated { get; init; }

    /// <summary>Your subscription's id, when the checkout stamped it and the provider reports it back.</summary>
    public Guid? LocalSubscriptionId { get; init; }
}
