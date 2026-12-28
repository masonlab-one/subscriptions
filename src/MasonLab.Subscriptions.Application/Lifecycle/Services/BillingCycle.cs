using MasonLab.Subscriptions.Application.Lifecycle.Models;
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

    /// <summary>
    /// What the next renewal at <paramref name="price"/> bills before account credit: the units it will hold (a scheduled
    /// quantity first) and the introductory amount while periods are left (<see cref="Subscription.IntroAppliesTo"/>).
    /// Use it for a renewal notice; it changes nothing.
    /// </summary>
    /// <param name="subscription">The subscription renewing.</param>
    /// <param name="price">The price the renewal bills (<see cref="RenewalBasis"/>).</param>
    /// <returns>The quote, unrounded.</returns>
    public static RenewalQuote QuoteRenewal(Subscription subscription, Price price)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(price);
        var units = price.IsPerUnit ? subscription.PendingQuantity ?? subscription.Quantity ?? price.DefaultQuantity : null;
        var full = price.AmountFor(units);
        return subscription.IntroAppliesTo(price)
            ? new RenewalQuote(units, full, subscription.IntroAmountFor(price, units), subscription.IntroPeriodsUsed + 1, subscription.IntroPeriods)
            : new RenewalQuote(units, full, full, null, null);
    }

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
