using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>A move to another price, or another quantity of the same one, for a subscription the provider bills.</summary>
/// <param name="ProviderSubscriptionId">The provider's subscription id.</param>
/// <param name="PriceId">Your price moved to (the current one for a quantity change).</param>
/// <param name="ProviderPriceId">The provider's id that price lists for this provider.</param>
/// <param name="Quantity">The units held on a per-unit price, or null to keep the provider's current quantity.</param>
/// <param name="Proration">When the change is charged and takes effect.</param>
public sealed record ProviderSubscriptionChange(
    string ProviderSubscriptionId,
    Guid PriceId,
    string ProviderPriceId,
    int? Quantity,
    ProviderProration Proration)
{
    /// <summary>
    /// A key the provider uses to run a repeated call only once, such as your change request's id; null lets the
    /// connector make one per call.
    /// </summary>
    public string? IdempotencyKey { get; init; }
}
