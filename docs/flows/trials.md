# Trials

_Step 10 of 20 in the [reading order](../README.md#reading-order)._

A plan's `TrialDays` is how long a new subscription may use the plan before paying. The trial is a period like any
other: `PeriodStart` is when it began and `PeriodEnd` is when it ends.

```mermaid
flowchart LR
    new[Incomplete] -->|StartTrial| trial[Trialing]
    trial -->|paid| active[Active]
    trial -->|TrialEnd, unpaid| grace[Grace]
    grace -->|paid| active
    grace -->|GraceEnd| locked[Locked]
```

## Starting a trial

```csharp
var subscription = new Subscription(subscriberId, plan.Id, price.Id);
if (plan.TrialDays > 0)
{
    subscription.StartTrial(now, now.AddDays(plan.TrialDays));
}
```

`StartTrial` only works from `Incomplete`. A provider that runs the trial itself (Polar does) reports `Trialing`, and
[provider sync](webhooks.md) starts the trial for you with
the provider's dates.

## During the trial

- Access is `Full`.
- A plan change applies at once: `PlanChangePolicy.Decide` returns `Applied`, because there is no paid period to protect.
  See [Plan changes](plan-changes.md).
- An operator can give more time with `ExtendTrial(newEnd)`. The new end must be later than the current one.
- Scheduled changes (`ScheduleChange`, `ScheduleQuantity`) are refused: a trial has no renewal to schedule them for.

## Reminder and end

The [sweep](renewals-and-sweep.md) reports two actions
for a trialing subscription:

| Action | Due at | What to do |
| --- | --- | --- |
| `TrialEnding` | `PeriodEnd - TrialEndingNoticeDays` (3 by default) | Send the "your trial ends soon" message. Changes nothing. |
| `TrialEnd` | `PeriodEnd` | `SubscriptionSweep.Apply` moves it to Grace for the plan's `GraceDays`, counted from the trial end. |

With `GraceDays = 0` the grace ends at the trial end, so the next sweep locks it.

## Converting to paid

Any payment ends the trial and starts a paid cycle from the payment date:

```csharp
// Manual billing: invoice now, the payment activates it.
var invoice = ManualBilling.InvoiceFirstPeriod(subscription, plan, price, issuedAt: now, dueDays: 7).Value!;

// A provider: its first OrderPaid or Active report runs SubscriptionLifecycle.Pay / AlignToProvider.
```

`Activate` is allowed from Trialing and from Grace, so a subscriber who pays a day after the trial ended is back to
`Active` with a fresh cycle.

## Introductory prices are separate

A trial is free time. An introductory price is a lower amount for the first paid periods (`Price.SetIntro`). A
subscription gets an intro price once per plan (`IsIntroEligible`), and a plan held only in a trial still counts as held.
See [Checkout](checkout.md).

---

<!-- nav -->

- Previous: [Checkout and first payment](checkout.md)
- [Documentation home](../README.md)
- Next: [Webhooks and provider sync](webhooks.md)
