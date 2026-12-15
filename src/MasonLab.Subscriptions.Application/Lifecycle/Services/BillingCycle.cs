using MasonLab.Subscriptions.Application.Billing.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Application.Lifecycle.Services;

/// <summary>
/// The cycle rules every subscription follows: the price a renewal bills, when its next period ends, what a payment does,
/// and what the subscriber is asked to do.
/// </summary>
public static class BillingCycle
{
    /// <summary>The price the next period bills: the change scheduled for the renewal when there is one, else the current price.</summary>
    public static Price? RenewalBasis(Price? scheduled, Price? current) => scheduled ?? current;

    /// <summary>When the period after the current one ends, counted on the cycle's anchor so a clamped month-end does not stick.</summary>
    public static DateTime NextPeriodEnd(Subscription subscription, BillingInterval interval)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        return BillingPeriods.End(subscription.BillingAnchor, subscription.PeriodEnd, interval);
    }

    /// <summary>What a payment for a period ending at <paramref name="paidPeriodEnd"/> does to the subscription.</summary>
    public static PaymentStep StepFor(Subscription subscription, DateTime paidPeriodEnd)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        return subscription.State switch
        {
            SubscriptionState.PastDue => PaymentStep.Recover,

            // Only a later boundary renews: the same end read back at another precision is the period already paid.
            SubscriptionState.Active => BillingPeriods.IsLater(paidPeriodEnd, subscription.PeriodEnd) ? PaymentStep.Renew : PaymentStep.None,
            _ => PaymentStep.Start,
        };
    }

    /// <summary>What the subscriber is asked to do: pay while in grace or locked unpaid, call the operator when a contract ended.</summary>
    public static BillingPrompt PromptFor(AccessState accessState, BillingMode billingMode) => accessState switch
    {
        AccessState.Full => BillingPrompt.None,
        AccessState.Locked when billingMode == BillingMode.Contract => BillingPrompt.ContactOperator,
        _ => BillingPrompt.Payment,
    };
}
