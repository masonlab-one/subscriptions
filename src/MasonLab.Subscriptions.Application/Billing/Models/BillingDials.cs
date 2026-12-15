using MasonLab.Subscriptions.Application.Lifecycle.Services;

namespace MasonLab.Subscriptions.Application.Billing.Models;

/// <summary>
/// The time-based settings the schedule reads, in days.
/// </summary>
/// <param name="ManualOverdueDays">How long an open invoice may stay unpaid before the subscription is past due.</param>
/// <param name="TrialEndingNoticeDays">How long before a trial ends the subscriber is reminded.</param>
/// <param name="GraceEndingNoticeDays">How long before a grace period ends the subscriber is reminded.</param>
/// <param name="RenewalNoticeDays">How long before a renewal that needs a notice (see <see cref="RenewalNotice"/>) it is sent.</param>
public sealed record BillingDials(int ManualOverdueDays, int TrialEndingNoticeDays, int GraceEndingNoticeDays, int RenewalNoticeDays)
{
    /// <summary>7 overdue days; reminders 3 days before a trial ends, 1 day before grace ends, 14 days before a renewal.</summary>
    public static BillingDials Defaults { get; } = new(7, 3, 1, 14);
}
