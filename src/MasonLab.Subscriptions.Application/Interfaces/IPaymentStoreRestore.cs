using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Interfaces;

/// <summary>
/// An app-store provider that restores every purchase an app found on a device: subscriptions, ended ones included,
/// and one-off purchases. <see cref="IPaymentStorePurchases.RestorePurchasesAsync"/> returns live subscriptions only.
/// </summary>
public interface IPaymentStoreRestore : IPaymentProvider
{
    /// <summary>
    /// Checks the purchases an app found (after a reinstall, or on a new device) and reads all of them, confirming any
    /// live subscription that was not confirmed yet.
    /// </summary>
    /// <param name="subscriberId">Your subscriber restoring them.</param>
    /// <param name="purchases">The purchases the app found.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The subscriptions and one-off purchases among them (empty lists when none), or the refusal.</returns>
    Task<Result<StoreRestore>> RestoreAllAsync(
        string subscriberId, IReadOnlyList<StorePurchase> purchases, CancellationToken cancellationToken = default);
}
