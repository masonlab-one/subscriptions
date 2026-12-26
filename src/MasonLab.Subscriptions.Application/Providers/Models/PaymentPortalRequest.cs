namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>The subscriber whose billing portal opens, and where the provider returns them.</summary>
/// <param name="SubscriberId">The subscriber.</param>
/// <param name="ReturnUrl">Where the provider sends them back.</param>
public sealed record PaymentPortalRequest(string SubscriberId, Uri ReturnUrl)
{
    /// <summary>The provider's customer id bound to the subscription, for providers that open the portal by customer.</summary>
    public string? ProviderCustomerId { get; init; }
}
