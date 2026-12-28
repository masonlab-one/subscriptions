namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>Everything a store reports for the purchases an app found on a device.</summary>
/// <param name="Subscriptions">Every subscription among them, live or ended at the store (its status says which).</param>
/// <param name="OneOffPurchases">The one-off purchases among them.</param>
public sealed record StoreRestore(IReadOnlyList<ProviderSubscriptionState> Subscriptions, IReadOnlyList<ProviderOneOffOrder> OneOffPurchases);
