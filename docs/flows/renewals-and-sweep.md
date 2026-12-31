# Renewals and the sweep

_Step 13 of 21 in the [reading order](../README.md#reading-order)._

Everything that happens because time passed (a trial ends, a renewal is due, an invoice is overdue, grace runs out, a
reminder is due) is found by one background job, the sweep. The engine decides what is due; your job loads the
subscriptions, applies the action, sends the messages and saves. The [Hosting](hosting.md) package ships this job.

## When a subscription is due

`Subscription.RenewalAt` is when the sweep should next look at it. Every edge that sets a period sets it to the period
end; after each sweep you set it to the next instant that matters with `SubscriptionSchedule.NextReviewAt`. Index it
(the EF Core package does) and query `RenewalAt <= now`.

## What is due

`SubscriptionSchedule.DueAction(subscription, openInvoiceDueAt, dials, now)` returns the most consequential action due
now, or null:

| Order | Action | State | Due at | Changes |
| --- | --- | --- | --- | --- |
| 1 | `ContractTermEnd` | Active, PastDue, Grace with a contract term | `ContractTermEnd` | Lock |
| 2 | `TrialEnd` | Trialing | `PeriodEnd` | Grace from the trial end |
| 3 | `PeriodEndCancel` | Active, cancelling | `PeriodEnd` | Lock |
| 4 | `GraceEnd` | Grace | `GraceEndsAt` | Lock |
| 5 | `Overdue` | Active with an open invoice, or PastDue | invoice due date (or `PeriodEnd`) + `ManualOverdueDays` | Active: PastDue. PastDue: Grace from now |
| 6 | `Renewal` | Active, not cancelling | `PeriodEnd` | Nothing; renew it yourself (below) |
| 7 | `TrialEnding` | Trialing | `PeriodEnd - TrialEndingNoticeDays` | Nothing; send a reminder |
| 8 | `GraceEnding` | Grace | `GraceEndsAt - GraceEndingNoticeDays` | Nothing; send a reminder |
| 9 | `RenewalUpcoming` | Active with a price | `PeriodEnd - RenewalNoticeDays` | Nothing; send a notice if `RenewalNotice.Applies` |

`BillingDials` holds the day counts. `BillingDials.Defaults` is 7 overdue days, and reminders 3 days before a trial
ends, 1 day before grace ends and 14 days before a renewal.

```mermaid
flowchart TD
    q[Subscriptions with RenewalAt <= now] --> due{DueAction}
    due -->|null| next
    due -->|reminder| send[Send the message] --> next
    due -->|Renewal| renew[Manual: ManualBilling.Renew<br/>Provider: nothing, it renews itself] --> next
    due -->|edge| apply[SubscriptionSweep.Apply] --> next
    next[ScheduleReview NextReviewAt] --> save[Save]
```

## The job

```csharp
var dials = BillingDials.Defaults;
var now = time.GetUtcNow().UtcDateTime;

foreach (var subscription in await context.ClaimDueAsync(now, lease: TimeSpan.FromMinutes(5), take: 100, ct))
{
    var plan = await context.Set<Plan>().SingleAsync(p => p.Id == subscription.PlanId, ct);
    var openInvoices = await context.Set<Invoice>()
        .Where(i => i.SubscriptionId == subscription.Id && i.Status == InvoiceStatus.Open)
        .Select(i => new { i.PeriodStart, i.DueAt })
        .ToListAsync(ct);
    var openDueAt = SubscriptionSchedule.OpenInvoiceDueAt(
        subscription, openInvoices.Select(i => (i.PeriodStart, i.DueAt)));

    var action = SubscriptionSchedule.DueAction(subscription, openDueAt, dials, now);
    switch (action)
    {
        case null:
            break;
        case var reminder when SubscriptionSchedule.IsReminder(reminder.Value):
            await notifications.SendAsync(subscription, reminder.Value, ct);
            break;
        case SubscriptionAction.Renewal when subscription.Provider == PaymentProviders.Manual:
            await RenewByHandAsync(subscription, plan, now, ct);   // ManualBilling.Renew + save the invoice
            break;
        default:
            if (SubscriptionSweep.Apply(subscription, plan, action.Value, now) is { } refused)
            {
                logger.LogWarning("Sweep refused {Action} on {Id}: {Message}", action, subscription.Id, refused.Message);
            }
            break;
    }

    subscription.ScheduleReview(SubscriptionSchedule.NextReviewAt(subscription, openDueAt, dials, justSent: action));
    context.ReleaseClaim(subscription);
}

await context.SaveChangesAsync(ct);
```

Notes:

- Pass `justSent` so a reminder you just sent is not due again before the end it announces.
- `OpenInvoiceDueAt` only counts invoices for the current or next period, so an unpaid mid-period upgrade invoice
  never makes a paid plan past due.
- A subscription with nothing ahead (Incomplete, Locked) gets `SubscriptionSchedule.Never` (year 9999).
- `ClaimDueAsync` leases each row to one worker, so several app instances can run the job at once. A worker that dies
  loses its lease when it expires. See [EF Core storage](ef-core.md).

## Renewals

A **provider** subscription renews at the provider. Its order and subscription events move your period forward
(`SubscriptionLifecycle.Pay`); the `Renewal` action changes nothing.

A **manual** subscription renews in the sweep with `ManualBilling.Renew(subscription, plan, price, issuedAt, dueDays)`.
It applies a scheduled plan or quantity change first, issues the next period's invoice and calls `Renew`, so access
continues while the invoice is open. The overdue clock then moves an unpaid invoice to PastDue, then Grace, then the lock.
Pick the price with `BillingCycle.RenewalBasis(scheduledPrice, currentPrice)`.

Period ends come from `BillingCycle.NextPeriodEnd(subscription, interval)`, counted on the billing anchor so a
subscription started on the 31st keeps renewing on the last day of each month.

## Renewal notices

Some places require telling subscribers before a renewal charges them. `RenewalNotice.Applies(mode, current, renewal,
chargeChanges)` is true for every yearly renewal and for any renewal whose price changes (a scheduled change, a new
price, an intro or discount ending), never for contracts or free renewals. Store `RenewalNotice.ChangeKey(subscription,
renewal)` with the message you sent: it is one per cycle and price, so a later price change is announced again.

`BillingCycle.QuoteRenewal(subscription, price)` says what the renewal will bill before account credit: the units it
will hold (scheduled ones first), the full amount, and the introductory amount while periods are left
(`IntroPeriod` of `IntroPeriods`, with `DiscountAmount`). A scheduled move to a plan the subscriber never held quotes
the first period of that plan's introductory price, as `ManualBilling.Renew` bills it. It changes nothing, so it is safe
to call for the notice.

---

<!-- nav -->

- Previous: [Entitlements](entitlements.md)
- [Documentation home](../README.md)
- Next: [Running it in the background](hosting.md)
