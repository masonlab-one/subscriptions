namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>A refund asked of a provider.</summary>
/// <param name="PaymentReference">The payment refunded: the provider's order id, or your manual reference.</param>
/// <param name="Amount">The amount to pay back, in major units.</param>
/// <param name="Currency">The ISO 4217 currency.</param>
/// <param name="Reason">Why, in words.</param>
public sealed record ProviderRefundRequest(string PaymentReference, decimal Amount, string Currency, string Reason)
{
    /// <summary>For a refund paid out by hand: the transfer or receipt it was paid under. Required by Manual.</summary>
    public string? PayoutReference { get; init; }

    /// <summary>
    /// A key the provider uses to run a repeated call only once, such as your request's id; null lets the connector make
    /// one per call.
    /// </summary>
    public string? IdempotencyKey { get; init; }
}
