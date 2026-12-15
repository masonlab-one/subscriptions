using MasonLab.Subscriptions.Application.Billing.Models;
using MasonLab.Subscriptions.Application.Billing.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Application.Lifecycle.Services;

/// <summary>
/// When each time-driven action falls due. A sweep picks up a subscription once <see cref="Subscription.RenewalAt"/>
/// passes, so keep it at the earliest instant <see cref="NextReviewAt"/> names.
/// </summary>
public static class SubscriptionSchedule
{
    /// <summary>The review instant of a subscription with nothing ahead of it (Incomplete or Locked).</summary>
    public static readonly DateTime Never = new(9999, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>The most consequential action due at <paramref name="now"/>, or null when none is.</summary>
    public static SubscriptionAction? DueAction(Subscription subscription, DateTime? openInvoiceDueAt, BillingDials dials, DateTime now) =>
        Candidates(subscription, openInvoiceDueAt, dials)
            .Where(candidate => candidate.At <= now)
            .Select(candidate => (SubscriptionAction?)candidate.Action)
            .FirstOrDefault();

    /// <summary>The instant <paramref name="action"/> falls due, the anchor a grace period counts from; null when it is not ahead.</summary>
    public static DateTime? DueAt(SubscriptionAction action, Subscription subscription, DateTime? openInvoiceDueAt, BillingDials dials) =>
        Candidates(subscription, openInvoiceDueAt, dials)
            .Where(candidate => candidate.Action == action)
            .Select(candidate => (DateTime?)candidate.At)
            .FirstOrDefault();

    /// <summary>
    /// When the sweep should next look: the earliest action ahead, leaving out the reminder just sent so it is not sent
    /// again before the end it announces.
    /// </summary>
    public static DateTime NextReviewAt(
        Subscription subscription, DateTime? openInvoiceDueAt, BillingDials dials, SubscriptionAction? justSent = null) =>
        Candidates(subscription, openInvoiceDueAt, dials)
            .Where(candidate => candidate.Action != justSent || !IsReminder(candidate.Action))
            .Select(candidate => candidate.At)
            .DefaultIfEmpty(Never)
            .Min();

    /// <summary>True for an action that only reminds and changes nothing.</summary>
    public static bool IsReminder(SubscriptionAction action) =>
        action is SubscriptionAction.TrialEnding or SubscriptionAction.GraceEnding or SubscriptionAction.RenewalUpcoming;

    /// <summary>
    /// When the oldest counting open invoice fell due: only the current or next period's, so an unpaid mid-period upgrade
    /// never degrades a paid plan. Boundaries match within <see cref="BillingPeriods.SameBoundaryTolerance"/>.
    /// </summary>
    public static DateTime? OpenInvoiceDueAt(Subscription subscription, IEnumerable<(DateTime PeriodStart, DateTime DueAt)> openInvoices)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(openInvoices);
        return openInvoices
            .Where(invoice => BillingPeriods.IsSameBoundary(invoice.PeriodStart, subscription.PeriodStart)
                || BillingPeriods.IsSameBoundary(invoice.PeriodStart, subscription.PeriodEnd))
            .Select(invoice => (DateTime?)invoice.DueAt)
            .Min();
    }

    // Yielded most consequential first: an end already due wins over its own reminder.
    private static IEnumerable<(SubscriptionAction Action, DateTime At)> Candidates(
        Subscription subscription, DateTime? openInvoiceDueAt, BillingDials dials)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(dials);
        return Iterate(subscription, openInvoiceDueAt, dials);
    }

    private static IEnumerable<(SubscriptionAction Action, DateTime At)> Iterate(
        Subscription subscription, DateTime? openInvoiceDueAt, BillingDials dials)
    {
        if (subscription.ContractTermEnd is { } termEnd
            && subscription.State is SubscriptionState.Active or SubscriptionState.PastDue or SubscriptionState.Grace)
        {
            yield return (SubscriptionAction.ContractTermEnd, termEnd);
        }

        switch (subscription.State)
        {
            case SubscriptionState.Trialing:
                yield return (SubscriptionAction.TrialEnd, subscription.PeriodEnd);
                yield return (SubscriptionAction.TrialEnding, subscription.PeriodEnd.AddDays(-dials.TrialEndingNoticeDays));
                break;

            case SubscriptionState.Active when subscription.CancelAtPeriodEnd:
                yield return (SubscriptionAction.PeriodEndCancel, subscription.PeriodEnd);
                break;

            case SubscriptionState.Active:
                if (openInvoiceDueAt is { } dueAt)
                {
                    yield return (SubscriptionAction.Overdue, dueAt.AddDays(dials.ManualOverdueDays));
                }

                yield return (SubscriptionAction.Renewal, subscription.PeriodEnd);

                // Only a priced renewal can need the notice; RenewalNotice decides whether this one does.
                if (subscription.PriceId is not null)
                {
                    yield return (SubscriptionAction.RenewalUpcoming, subscription.PeriodEnd.AddDays(-dials.RenewalNoticeDays));
                }

                break;

            // Past due since its period ended, or since its oldest open invoice fell due.
            case SubscriptionState.PastDue:
                yield return (SubscriptionAction.Overdue, (openInvoiceDueAt ?? subscription.PeriodEnd).AddDays(dials.ManualOverdueDays));
                break;

            case SubscriptionState.Grace when subscription.GraceEndsAt is { } graceEndsAt:
                yield return (SubscriptionAction.GraceEnd, graceEndsAt);
                yield return (SubscriptionAction.GraceEnding, graceEndsAt.AddDays(-dials.GraceEndingNoticeDays));
                break;
        }
    }
}
