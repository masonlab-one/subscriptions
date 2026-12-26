namespace MasonLab.Subscriptions.Hosting.Application.Models;

/// <summary>What one reconciliation run did.</summary>
/// <param name="Requeued">Webhook deliveries pending too long, handed to the dispatcher again.</param>
/// <param name="Checked">Provider subscriptions read back and compared.</param>
/// <param name="Changed">Those where the local subscription moved to match.</param>
/// <param name="Drift">Those that would lose access, left for an operator.</param>
/// <param name="Skipped">Those not read because their provider was unavailable.</param>
/// <param name="Failed">Those that failed and wait for the next run.</param>
/// <param name="Recovered">
/// Subscriptions still waiting for their first payment that the provider had in fact started (every webhook for it lost),
/// found by listing the subscriber's subscriptions, bound and applied.
/// </param>
public sealed record ReconcileReport(int Requeued, int Checked, int Changed, int Drift, int Skipped, int Failed, int Recovered = 0);
