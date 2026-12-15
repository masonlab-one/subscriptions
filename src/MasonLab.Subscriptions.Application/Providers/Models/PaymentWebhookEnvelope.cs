namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>A delivery whose signature verified: the provider's event id (unique per provider), its type and JSON body.</summary>
/// <param name="ProviderEventId">The provider's event id: store it under a unique index to drop redeliveries.</param>
/// <param name="EventType">The provider's event type.</param>
/// <param name="Payload">The JSON body.</param>
public sealed record PaymentWebhookEnvelope(string ProviderEventId, string EventType, string Payload);
