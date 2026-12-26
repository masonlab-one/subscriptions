namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>A one-off checkout: the purchase is stamped on the provider's order so its paid event finds it.</summary>
/// <param name="SubscriberId">The subscriber buying.</param>
/// <param name="PurchaseId">Your purchase record.</param>
/// <param name="PriceId">Your one-off price sold.</param>
/// <param name="ProviderPriceId">The provider's product or price id linked to it.</param>
/// <param name="Currency">The price's ISO 4217 currency.</param>
/// <param name="CustomerName">The name the provider shows on the customer.</param>
/// <param name="CustomerEmail">The customer's email, prefilled when known.</param>
/// <param name="ReturnUrl">Where the provider sends the buyer after paying.</param>
public sealed record OneOffCheckoutRequest(
    string SubscriberId,
    Guid PurchaseId,
    Guid PriceId,
    string ProviderPriceId,
    string Currency,
    string CustomerName,
    string? CustomerEmail,
    Uri ReturnUrl)
{
    /// <summary>
    /// A key the provider uses to run a repeated call only once, such as your request's id; null lets the connector make
    /// one per call.
    /// </summary>
    public string? IdempotencyKey { get; init; }
}
