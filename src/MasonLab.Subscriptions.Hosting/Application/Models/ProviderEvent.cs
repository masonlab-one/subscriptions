using MasonLab.Subscriptions.Application.Providers.Models;

namespace MasonLab.Subscriptions.Hosting.Application.Models;

/// <summary>One provider event, mapped and ready to apply.</summary>
/// <param name="Entry">The stored delivery.</param>
/// <param name="Facts">What the provider's mapper read from it.</param>
/// <param name="State">The provider subscription as read back just now, when the event names one; null otherwise.</param>
public sealed record ProviderEvent(WebhookInboxEntry Entry, PaymentEventFacts Facts, ProviderSubscriptionState? State)
{
    /// <summary>The provider that sent it.</summary>
    public string Provider => Entry.Provider;
}
