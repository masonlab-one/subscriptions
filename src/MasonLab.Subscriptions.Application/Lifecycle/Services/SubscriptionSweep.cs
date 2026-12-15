using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Lifecycle.Services;

/// <summary>
/// Applies the time-driven action <see cref="SubscriptionSchedule.DueAction"/> names. Run it from a background job for
/// each subscription whose <see cref="Subscription.RenewalAt"/> has passed, then set the next review with
/// <see cref="Subscription.ScheduleReview"/> and <see cref="SubscriptionSchedule.NextReviewAt"/>.
/// </summary>
public static class SubscriptionSweep
{
    /// <summary>
    /// Takes the edge <paramref name="action"/> implies: a trial or overdue payment enters grace, an ended grace,
    /// cancellation or contract locks. Reminders and <see cref="SubscriptionAction.Renewal"/> change nothing here: send
    /// the reminder, and renew a manually billed subscription with <c>ManualBilling.Renew</c> (a provider renews its own).
    /// </summary>
    /// <param name="subscription">The subscription due.</param>
    /// <param name="plan">Its plan, for the grace days.</param>
    /// <param name="action">The due action.</param>
    /// <param name="now">The instant of the sweep (UTC).</param>
    /// <returns>Null on success or when the action changes nothing, else the refusal.</returns>
    public static SubscriptionError? Apply(Subscription subscription, Plan plan, SubscriptionAction action, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(plan);
        return action switch
        {
            SubscriptionAction.ContractTermEnd => subscription.Lock(LockReason.ContractTermEnded),
            SubscriptionAction.TrialEnd => SubscriptionLifecycle.EnterGrace(subscription, plan, subscription.PeriodEnd),
            SubscriptionAction.PeriodEndCancel => subscription.Lock(LockReason.CanceledAtPeriodEnd),
            SubscriptionAction.GraceEnd => subscription.Lock(LockReason.GraceEnded),
            SubscriptionAction.Overdue => subscription.State == SubscriptionState.Active
                ? subscription.MarkPastDue()
                : SubscriptionLifecycle.EnterGrace(subscription, plan, now),
            _ => null,
        };
    }
}
