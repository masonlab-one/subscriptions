using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>A refund a provider reports on an order.</summary>
/// <param name="RefundId">The provider's refund id (unique per provider).</param>
/// <param name="OrderId">The order refunded: the payment's reference.</param>
/// <param name="SubscriptionId">The provider subscription the order billed, or null for a one-off order.</param>
/// <param name="AmountMinor">The amount before tax, in minor units.</param>
/// <param name="Currency">The ISO 4217 currency, upper case.</param>
/// <param name="Status">Where it stands.</param>
/// <param name="At">When the provider created it (UTC).</param>
public sealed record ProviderRefundReport(
    string RefundId,
    string OrderId,
    string? SubscriptionId,
    long AmountMinor,
    string Currency,
    RefundStatus Status,
    DateTime At);
