using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Plans.Services;

/// <summary>
/// The subscriber's plan changes, without I/O: a trial changes at once; an upgrade now (less unused time) or at renewal, a
/// downgrade only at renewal. Steps and units are part of the price: more units is an upgrade.
/// </summary>
public static class PlanChangePolicy
{
    /// <summary>The refusal when the chosen price is the current one and nothing is scheduled.</summary>
    public const string PlanUnchanged = "That is already the current plan.";

    /// <summary>The refusal while the subscription ends at its period end.</summary>
    public const string ChangeWhileCancelling = "The subscription ends at its period end; undo the cancellation to change the plan.";

    /// <summary>The refusal of an immediate downgrade.</summary>
    public const string DowngradeAtRenewalOnly = "A downgrade takes effect at the next renewal.";

    /// <summary>The amount per month at <paramref name="quantity"/> units: a yearly price counts a twelfth of its amount.</summary>
    public static decimal MonthlyAmount(Price price, int? quantity = null)
    {
        ArgumentNullException.ThrowIfNull(price);
        var amount = price.AmountFor(quantity);
        return price.Interval == BillingInterval.Yearly ? amount / 12 : amount;
    }

    /// <summary>
    /// Whether <paramref name="target"/> at <paramref name="targetQuantity"/> is the current price at
    /// <paramref name="currentQuantity"/>: the same plan, interval, step and units, whatever the currency.
    /// </summary>
    public static bool IsCurrent(Price? current, Price target, int? currentQuantity = null, int? targetQuantity = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        return current is not null && current.PlanId == target.PlanId && current.Interval == target.Interval
            && SameScale(current, target, currentQuantity, targetQuantity);
    }

    /// <summary>
    /// An upgrade is dearer per month; on the same plan Monthly to Yearly is up and Yearly to Monthly down whatever
    /// the discount, and an equal monthly amount elsewhere counts only a move to Yearly as up.
    /// </summary>
    public static PlanChangeDirection DirectionOf(Price? current, Price target, int? currentQuantity = null, int? targetQuantity = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (current is null)
        {
            return target.AmountFor(targetQuantity) > 0 ? PlanChangeDirection.Upgrade : PlanChangeDirection.Downgrade;
        }

        var toYearly = current.Interval == BillingInterval.Monthly && target.Interval == BillingInterval.Yearly;
        var compared = current.PlanId == target.PlanId && SameScale(current, target, currentQuantity, targetQuantity)
            ? 0
            : MonthlyAmount(target, targetQuantity).CompareTo(MonthlyAmount(current, currentQuantity));
        return compared > 0 || (compared == 0 && toYearly) ? PlanChangeDirection.Upgrade : PlanChangeDirection.Downgrade;
    }

    /// <summary>
    /// What the change to <paramref name="target"/> does, or why it is refused. <paramref name="current"/> is the current
    /// price in the subscriber's currency, so a currency changed since compares like for like.
    /// </summary>
    /// <param name="subscription">The subscription changing.</param>
    /// <param name="current">The current price, in the currency the target is in; null on a free or contract plan.</param>
    /// <param name="target">The price chosen.</param>
    /// <param name="immediate">True when the subscriber asks for the change now rather than at the renewal.</param>
    /// <param name="targetQuantity">The units chosen on a per-unit price.</param>
    public static Result<PlanChangeOutcome> Decide(
        Subscription subscription, Price? current, Price target, bool immediate, int? targetQuantity = null)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        if (IsCurrent(current, target, subscription.Quantity, targetQuantity))
        {
            return subscription.PendingPriceId is null && subscription.PendingQuantity is null
                ? Result.Failure<PlanChangeOutcome>(SubscriptionError.Conflict(PlanUnchanged))
                : Result.Success(PlanChangeOutcome.Cleared);
        }

        // A trial has no paid period to protect.
        if (subscription.State is SubscriptionState.Trialing or SubscriptionState.Incomplete)
        {
            return Result.Success(PlanChangeOutcome.Applied);
        }

        if (subscription.CancelAtPeriodEnd)
        {
            return Result.Failure<PlanChangeOutcome>(SubscriptionError.Conflict(ChangeWhileCancelling));
        }

        if (!immediate)
        {
            return Result.Success(PlanChangeOutcome.Scheduled);
        }

        return DirectionOf(current, target, subscription.Quantity, targetQuantity) == PlanChangeDirection.Upgrade
            ? Result.Success(PlanChangeOutcome.AwaitingPayment)
            : Result.Failure<PlanChangeOutcome>(SubscriptionError.Conflict(DowngradeAtRenewalOnly));
    }

    /// <summary>
    /// Whether an immediate upgrade credits the current period's unused time: only a paid, self-serve Active period
    /// billed in the target's currency (never a trial, an unpaid period or a contract).
    /// </summary>
    public static bool EarnsCredit(Subscription subscription, BillingMode billingMode, Price? current, Price target, bool currentPeriodUnpaid)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(target);
        return billingMode == BillingMode.Subscription
            && subscription.State == SubscriptionState.Active
            && !currentPeriodUnpaid
            && current is not null
            && current.AmountFor(subscription.Quantity) > 0
            && string.Equals(current.Currency, target.Currency, StringComparison.OrdinalIgnoreCase);
    }

    // The same step, and for a per-unit price the same units.
    private static bool SameScale(Price current, Price target, int? currentQuantity, int? targetQuantity) =>
        current.Quantity == target.Quantity && (!target.IsPerUnit || currentQuantity == targetQuantity);
}
