using MasonLab.Subscriptions.Application.Billing.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Lifecycle.Services;

/// <summary>
/// The transitions a payment, an upgrade or a provider's report implies, composed from the <see cref="Subscription"/>
/// edges. Each returns null on success; a refused edge changes nothing and returns why.
/// </summary>
public static class SubscriptionLifecycle
{
    /// <summary>
    /// A paid period: a new cycle from Incomplete, Trialing, Grace or Locked (an unlock); recovery and, for a later end,
    /// renewal from PastDue; renewal from Active only for a later end. A payment for the period already running changes
    /// nothing.
    /// </summary>
    /// <param name="subscription">The subscription paid for.</param>
    /// <param name="paidAt">When the payment arrived: the start of a new cycle.</param>
    /// <param name="periodEnd">The end of the period the payment covers.</param>
    /// <returns>Null on success, else the refusal.</returns>
    public static SubscriptionError? Pay(Subscription subscription, DateTime paidAt, DateTime periodEnd)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        return BillingCycle.StepFor(subscription, periodEnd) switch
        {
            PaymentStep.Recover => subscription.Recover() ?? RenewIfLater(subscription, periodEnd),
            PaymentStep.Renew => subscription.Renew(periodEnd),
            PaymentStep.None => null,
            _ => Start(subscription, paidAt, periodEnd),
        };
    }

    /// <summary>
    /// A paid upgrade: the cycle restarts on <paramref name="periodStart"/>, recovering a PastDue subscription first and
    /// starting (or unlocking) any other.
    /// </summary>
    /// <param name="subscription">The subscription upgraded.</param>
    /// <param name="periodStart">The upgrade day: the new cycle's start.</param>
    /// <param name="periodEnd">The new cycle's end.</param>
    /// <returns>Null on success, else the refusal.</returns>
    public static SubscriptionError? PayUpgrade(Subscription subscription, DateTime periodStart, DateTime periodEnd)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        return subscription.State switch
        {
            SubscriptionState.PastDue => subscription.Recover() ?? subscription.RestartCycle(periodStart, periodEnd),
            SubscriptionState.Active => subscription.RestartCycle(periodStart, periodEnd),
            _ => Start(subscription, periodStart, periodEnd),
        };
    }

    /// <summary>
    /// A provider subscription's first report: the cycle restarts on the provider's period, so both renew in step.
    /// </summary>
    /// <param name="subscription">The subscription the provider bills.</param>
    /// <param name="periodStart">The provider's period start.</param>
    /// <param name="periodEnd">The provider's period end.</param>
    /// <returns>Null on success, else the refusal.</returns>
    public static SubscriptionError? AlignToProvider(Subscription subscription, DateTime periodStart, DateTime periodEnd) =>
        PayUpgrade(subscription, periodStart, periodEnd);

    /// <summary>Trialing or PastDue to Grace, for the plan's grace days counted from <paramref name="from"/>.</summary>
    /// <param name="subscription">The subscription whose payment is overdue.</param>
    /// <param name="plan">The subscription's plan, for its grace days.</param>
    /// <param name="from">The instant the grace counts from: the trial end or the overdue instant.</param>
    /// <returns>Null on success, else the refusal.</returns>
    public static SubscriptionError? EnterGrace(Subscription subscription, Plan plan, DateTime from)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(plan);
        return subscription.EnterGrace(from.AddDays(plan.GraceDays));
    }

    // A Locked subscription unlocks; any other activates.
    private static SubscriptionError? Start(Subscription subscription, DateTime periodStart, DateTime periodEnd) =>
        subscription.State == SubscriptionState.Locked
            ? subscription.Unlock(periodStart, periodEnd)
            : subscription.Activate(periodStart, periodEnd);

    // Only a later boundary renews: the same end read back at another precision is the period already paid.
    private static SubscriptionError? RenewIfLater(Subscription subscription, DateTime periodEnd) =>
        BillingPeriods.IsLater(periodEnd, subscription.PeriodEnd) ? subscription.Renew(periodEnd) : null;
}
