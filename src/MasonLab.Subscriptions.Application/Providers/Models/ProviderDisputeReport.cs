using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>A payer's dispute (chargeback) a provider reports on the order it challenges.</summary>
/// <param name="DisputeId">The provider's dispute id.</param>
/// <param name="OrderId">The order disputed: the payment's reference.</param>
/// <param name="SubscriptionId">The provider subscription the order billed, or null.</param>
/// <param name="AmountMinor">The disputed amount, in minor units.</param>
/// <param name="Currency">The ISO 4217 currency, upper case.</param>
/// <param name="Outcome">Open, lost or won.</param>
/// <param name="At">When the provider reported it (UTC).</param>
public sealed record ProviderDisputeReport(
    string DisputeId,
    string OrderId,
    string? SubscriptionId,
    long AmountMinor,
    string Currency,
    DisputeOutcome Outcome,
    DateTime At);
