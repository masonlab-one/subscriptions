using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Interfaces;

/// <summary>
/// An app store (Google Play, the App Store) where the purchase happens in the app, not on a hosted checkout page: your
/// server confirms each purchase with the store and restores a subscriber's purchases on a new device. Bind the
/// subscription to the returned state (<c>BindProvider</c>, then <c>ProviderStateSync.Apply</c>).
/// </summary>
public interface IPaymentStorePurchases : IPaymentProvider
{
    /// <summary>
    /// Checks a purchase with the store, confirms (acknowledges) it where the store needs that (Google Play refunds a
    /// subscription purchase left unacknowledged for three days), and reads the subscription it started. Safe to call
    /// again for the same purchase.
    /// </summary>
    /// <param name="subscriberId">Your subscriber who made the purchase.</param>
    /// <param name="purchase">The purchase as the app reported it.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>
    /// The subscription's state, or the refusal: <c>Unauthorized</c> when the purchase is not genuine or belongs to
    /// another account, <c>NotFound</c> when the store does not know it, <c>ProviderUnavailable</c> to retry.
    /// </returns>
    Task<Result<ProviderSubscriptionState>> ConfirmPurchaseAsync(string subscriberId, StorePurchase purchase, CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks the purchases an app found on a device (after a reinstall, or on a new device) and reads the
    /// subscriptions that are still live, confirming any that were not confirmed yet.
    /// </summary>
    /// <param name="subscriberId">Your subscriber restoring them.</param>
    /// <param name="purchases">The purchases the app found.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The live subscriptions among them (empty when none), or the refusal.</returns>
    Task<Result<IReadOnlyList<ProviderSubscriptionState>>> RestorePurchasesAsync(
        string subscriberId, IReadOnlyList<StorePurchase> purchases, CancellationToken cancellationToken = default);
}
