using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>The refund a provider accepted: its own id (null for a payout by hand) and where it stands.</summary>
/// <param name="RefundId">The provider's refund id; null for a payout by hand.</param>
/// <param name="Status">Where it stands.</param>
public sealed record ProviderRefund(string? RefundId, RefundStatus Status);
