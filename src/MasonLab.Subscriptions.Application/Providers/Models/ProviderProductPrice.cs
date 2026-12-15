namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>One live price of a provider's product.</summary>
/// <param name="Currency">The ISO 4217 currency, upper case; empty when the provider names none.</param>
/// <param name="AmountMinor">The fixed amount in minor units; null for a price with no single amount.</param>
public sealed record ProviderProductPrice(string Currency, long? AmountMinor);
