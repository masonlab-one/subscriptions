namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>
/// A change the provider holds but has not applied: one waiting for its prorated payment, or one scheduled for the
/// renewal.
/// </summary>
/// <param name="ProviderPriceId">The provider's price id it moves to, or null when it keeps the price.</param>
/// <param name="Quantity">The quantity it moves to, or null when it keeps the quantity.</param>
/// <param name="AwaitingPayment">True when it waits for a payment, false when it waits for the renewal.</param>
/// <param name="At">When it lapses unpaid, or when it takes effect (UTC), or null when the provider does not say.</param>
public sealed record ProviderPendingChange(string? ProviderPriceId, int? Quantity, bool AwaitingPayment, DateTime? At);
