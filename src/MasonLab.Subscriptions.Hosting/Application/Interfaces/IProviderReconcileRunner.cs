using MasonLab.Subscriptions.Hosting.Application.Models;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Hosting.Application.Interfaces;

/// <summary>
/// The daily safety net: requeues webhook deliveries that never reached a worker, reads every bound provider
/// subscription back and applies it in <see cref="ProviderSyncMode.Reconciliation"/> mode (restoring access, never
/// taking it), then runs the registered reconcile steps. <see cref="ReconcileAsync"/> is the unit of work for your own
/// queue.
/// </summary>
public interface IProviderReconcileRunner
{
    /// <summary>A page of bound provider subscriptions, ordered by id.</summary>
    /// <param name="skip">How many to skip.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>Up to <see cref="SubscriptionHostingOptions.BatchSize"/> ids.</returns>
    Task<IReadOnlyList<Guid>> PageAsync(int skip, CancellationToken cancellationToken = default);

    /// <summary>Reads one subscription back from its provider and applies it.</summary>
    /// <param name="subscriptionId">The local subscription.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The outcome, or null when it was skipped (provider unavailable, or no longer bound).</returns>
    Task<ProviderSyncOutcome?> ReconcileAsync(Guid subscriptionId, CancellationToken cancellationToken = default);

    /// <summary>Runs the whole reconciliation.</summary>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>What it did.</returns>
    Task<ReconcileReport> RunAsync(CancellationToken cancellationToken = default);
}
