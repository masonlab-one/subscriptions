namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>A subscription its provider has ended for good.</summary>
/// <param name="AccessEndsAt">
/// When the provider itself ends access (UTC): the time it ended, or the end of the paid period for a provider that
/// leaves access until then.
/// </param>
public sealed record ProviderSubscriptionEnd(DateTime AccessEndsAt);
