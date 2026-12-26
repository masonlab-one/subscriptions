using MasonLab.Subscriptions.Hosting.Application.Models;

namespace MasonLab.Subscriptions.Hosting.Application.Interfaces;

/// <summary>
/// Sweeps due subscriptions: trial and grace ends, cancellations at period end, overdue invoices, manual renewals and
/// reminders. <see cref="ClaimDueAsync"/> and <see cref="SweepAsync"/> are the units of work for your own queue;
/// <see cref="RunAsync"/> does both until nothing is due.
/// </summary>
public interface ISubscriptionSweepRunner
{
    /// <summary>Claims up to <see cref="SubscriptionHostingOptions.BatchSize"/> due subscriptions for the sweep lease.</summary>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>Their ids, oldest review first.</returns>
    Task<IReadOnlyList<Guid>> ClaimDueAsync(CancellationToken cancellationToken = default);

    /// <summary>Applies whatever is due to one claimed subscription, schedules its next review and releases the claim.</summary>
    /// <param name="subscriptionId">A subscription this worker claimed.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The due action, or null when nothing was due.</returns>
    Task<SweepStep> SweepAsync(Guid subscriptionId, CancellationToken cancellationToken = default);

    /// <summary>Claims and sweeps batches until none are due.</summary>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>What it did.</returns>
    Task<SweepReport> RunAsync(CancellationToken cancellationToken = default);
}
