namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>A purchase an app made in an app store, as the app hands it to your server.</summary>
/// <param name="ProductId">The store's product (subscription) id that was bought.</param>
/// <param name="PurchaseToken">The store's proof of the purchase: a purchase token or a transaction id.</param>
/// <param name="AccountId">
/// The account id the app passed to the store with the purchase (for example an obfuscated subscriber id), or null when
/// it passed none; the provider checks it belongs to the subscriber.
/// </param>
public sealed record StorePurchase(string ProductId, string PurchaseToken, string? AccountId);
