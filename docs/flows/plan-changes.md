# Plan changes

_Step 13 of 18 in the [reading order](../README.md#reading-order)._

Subscribers move between plans, between monthly and yearly, and between seat counts. `PlanChangePolicy.Decide` says
what a change does; your app carries it out. The rule of thumb: an upgrade can happen now (the subscriber pays the
difference), a downgrade waits for the renewal (the subscriber keeps what they paid for).

## Deciding

```csharp
var decision = PlanChangePolicy.Decide(subscription, currentPrice, targetPrice, immediate: true, targetQuantity: seats);
```

`currentPrice` is the current price in the target's currency, so a subscriber who changed currency is compared like for
like.

```mermaid
flowchart TD
    start[Decide] --> same{Same price and units?}
    same -->|yes, nothing pending| unchanged[Conflict: PlanUnchanged]
    same -->|yes, a change pending| cleared[Cleared]
    same -->|no| trial{Trialing or Incomplete?}
    trial -->|yes| applied[Applied]
    trial -->|no| cancelling{Cancelling?}
    cancelling -->|yes| refuse1[Conflict: ChangeWhileCancelling]
    cancelling -->|no| now{Immediate?}
    now -->|no| scheduled[Scheduled]
    now -->|yes| up{Upgrade?}
    up -->|yes| awaiting[AwaitingPayment]
    up -->|no| refuse2[Conflict: DowngradeAtRenewalOnly]
```

The decision's outcome is a `PlanChangeOutcome`:

| Outcome | What you do |
| --- | --- |
| `Applied` | `subscription.ChangePlan(targetPrice.PlanId, targetPrice, seats)` now. |
| `Scheduled` | `subscription.ScheduleChange(targetPrice.Id, seats)`; it applies at the renewal. |
| `Cleared` | `subscription.ClearPendingChange()`: the subscriber chose the current plan again. |
| `AwaitingPayment` | Bill the upgrade now (below); change the plan once it is paid. |

## Which way is up

`PlanChangePolicy.IsCurrent(current, target, ...)` tells you whether a choice is the price and seats already held, to
grey it out. `PlanChangePolicy.DirectionOf(current, target, currentQuantity, targetQuantity)` returns a `PlanChangeDirection`
(`Upgrade` or `Downgrade`). It compares the monthly amount
(`MonthlyAmount`; a yearly price counts as a twelfth). More seats is an upgrade. On the same plan, monthly to yearly is
always up and yearly to monthly always down, whatever the yearly discount.

## Immediate upgrade

The subscriber pays for the new plan from today, less the unused part of what they already paid:

```csharp
var credit = PlanChangePolicy.EarnsCredit(subscription, BillingMode.Subscription, currentPrice, targetPrice, currentPeriodUnpaid: false)
    ? Proration.UnusedTimeCredit(currentPrice.AmountFor(subscription.Quantity), currentPrice.Currency,
        subscription.PeriodStart, subscription.PeriodEnd, now)
    : 0m;

var charge = InvoiceCharge.Compose(targetPrice.AmountFor(seats), unusedTimeCredit: credit, creditBalance: accountCredit);
// charge.Total is what the subscriber pays; charge.Excess is unused credit to keep as account credit.
```

Unused time earns credit only for a paid, self-serve Active period in the same currency (never a trial, an unpaid
period or a contract). When the upgrade is paid:

```csharp
subscription.ChangePlan(targetPrice.PlanId, targetPrice, seats);
SubscriptionLifecycle.PayUpgrade(subscription, periodStart: now, periodEnd: BillingPeriods.End(now, targetPrice.Interval));
```

`PayUpgrade` restarts the cycle on the upgrade day (recovering a PastDue subscription first).

Billing by hand, `ManualBilling` does all of the above in two calls. Nothing changes until the invoice is paid:

```csharp
var upgrade = ManualBilling.InvoiceUpgrade(
    subscription, proPlan, currentPrice, targetPrice, quantity: seats, at: now, dueDays: 3, creditBalance: accountCredit);
// upgrade.Value.Invoice: a Charge line, less an UnusedTimeCredit line and an AccountCredit line when they apply.
// upgrade.Value.ExcessCredit: unused credit beyond the total, to keep as account credit.
// Both come back as an UpgradeInvoice.

var payment = ManualBilling.RecordUpgradePayment(
    subscription, upgrade.Value!.Invoice, targetPrice, seats, amount, "bank transfer", reference, receivedAt);
```

A zero total needs no payment: `ManualBilling.CompleteUpgrade(subscription, invoice, targetPrice, seats, now)`. A
downgrade, a change during a trial and an unchanged price are refused (`Conflict`); change or schedule those directly.
If the current period was billed at an introductory price, pass what was paid as `paidForCurrentPeriod`, so the credit
is not worked out from the full price.

With a provider such as Polar, the provider prorates and charges; its order event arrives with `IsProrated` set and
the subscription event moves your period.

## At the renewal

A scheduled change is held in `PendingPriceId` and `PendingQuantity`. `ManualBilling.Renew` applies it before billing
the next period; with a provider, apply it when the provider reports the renewal. Scheduling is refused during a trial
(there is no renewal) and while cancelling.

## Seats

| Call | When |
| --- | --- |
| `ChangeQuantity(seats)` | More seats now, or any change during a trial. Withdraws fewer seats scheduled for the renewal. |
| `ScheduleQuantity(seats)` | Fewer seats from the renewal; the paid seats stay until then. |
| `ApplyPendingQuantity()` | At the renewal, when only the seat count changes. |

A per-unit price fits the count into its `MinUnits` and `MaxUnits` (`FitQuantity`) and quotes the amount
(`AmountFor`, `Quote`). `CheckQuantity(seats)` tells you whether a count is allowed before you offer it.

## Introductory prices

`ChangePlan` forfeits what is left of an intro price when leaving the plan, and grants the target price's intro terms
only on a plan the subscription never held (`IsIntroEligible`). It returns true when it granted them.

---

<!-- nav -->

- Previous: [Renewals and the sweep](renewals-and-sweep.md)
- [Documentation home](../README.md)
- Next: [Cancellation](cancellation.md)
