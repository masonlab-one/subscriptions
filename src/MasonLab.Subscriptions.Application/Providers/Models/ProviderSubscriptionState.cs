using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>
/// A subscription as its payment provider reports it: its ids, the subscriber and price the checkout named, the
/// provider's product, its status and period, and when the provider last changed it.
/// </summary>
/// <param name="SubscriptionId">The provider's subscription id.</param>
/// <param name="CustomerId">The provider's customer id.</param>
/// <param name="SubscriberId">The subscriber the checkout named, or null when the provider does not say.</param>
/// <param name="PriceId">Your price the checkout sold, or null when the provider does not say.</param>
/// <param name="ProductId">The provider's price (or product) id it bills now: the id your price lists for this provider.</param>
/// <param name="Status">The provider's status in this library's terms.</param>
/// <param name="CancelAtPeriodEnd">The provider stops billing at the period end.</param>
/// <param name="Ended">The provider ended it (revoked, or canceled and past its end), not merely set to cancel.</param>
/// <param name="PeriodStart">The provider's current period start (UTC).</param>
/// <param name="PeriodEnd">The provider's current period end (UTC).</param>
/// <param name="ModifiedAt">
/// When this state was true (UTC), to order reports: the provider's last change, or, for a provider that keeps no such
/// time, when the connector read it.
/// </param>
public sealed record ProviderSubscriptionState(
    string SubscriptionId,
    string CustomerId,
    string? SubscriberId,
    Guid? PriceId,
    string? ProductId,
    ProviderStatus Status,
    bool CancelAtPeriodEnd,
    bool Ended,
    DateTime PeriodStart,
    DateTime PeriodEnd,
    DateTime ModifiedAt)
{
    /// <summary>Your subscription's id, when the checkout stamped it and the provider reports it back; finds the subscription before it is bound.</summary>
    public Guid? LocalSubscriptionId { get; init; }

    /// <summary>The units billed on a per-unit (seat) price, or null when the provider does not say.</summary>
    public int? Quantity { get; init; }

    /// <summary>A change the provider holds but has not applied yet, or null.</summary>
    public ProviderPendingChange? PendingChange { get; init; }

    /// <summary>The provider's discount on the subscription now, or null for none or when the provider does not say.</summary>
    public string? ProviderDiscountId { get; init; }
}
