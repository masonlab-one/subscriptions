# Plan changes

_Step 15 of 21 in the [reading order](../README.md#reading-order)._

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
A trial has no paid period, so `ChangePlan` moves it with no invoice. A subscription in Grace (a trial that ended
unpaid, or a past-due one running out) can upgrade: it earns no credit, pays the new plan's full period, and the
payment starts it. Void its open renewal invoice once the upgrade is paid.

If the current period was billed at an introductory price, pass what was paid as `paidForCurrentPeriod`, so the credit
is not worked out from the full price. Seats added since are paid on their own invoices: pass those as
`AddedUnitsInvoices` on `UpgradeInvoiceOptions`, and each paid one adds the unused time of its own dates. Without
`PaidForCurrentPeriod` they are not needed, since the current price at the current seats already holds them.

The overload that takes `UpgradeInvoiceOptions` holds the same settings, plus a credit you work out yourself:

```csharp
var upgrade = ManualBilling.InvoiceUpgrade(
    subscription, proPlan, currentPrice, targetPrice, quantity: seats, at: now,
    new UpgradeInvoiceOptions(DueDays: 3) { CreditBalance = accountCredit, UnusedTimeCredit = creditFromPaidInvoices });
```

An example of the credit: 2 seats at 10 a month paid on January 1 (20.00), 3 seats added on January 11 (20.32 for 21
of 31 days), an upgrade on January 21 with 11 days left. The credit is 5 seats x 10 x 11/31 = 17.74, which is the
unused part of what was paid: 7.10 of the period invoice and 10.64 of the added seats. With
`PaidForCurrentPeriod = 20` and the added-seats invoice in `AddedUnitsInvoices`, it is the same 17.74.

`UnusedTimeCredit` replaces the credit this library would work out, for instance a sum over several paid invoices,
each over its own dates. It is never cut: what the invoice cannot absorb comes back as `ExcessCredit`, to keep as
account credit.

When the subscriber never held the target plan and its price has introductory terms, the upgrade invoice bills the
first introductory period, and completing the upgrade counts it as used.

With a provider, the provider prorates and charges: see [Changes billed by a provider](#changes-billed-by-a-provider).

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

### More seats mid-period, billed by hand

`ManualBilling.InvoiceAddedUnits` bills only the added seats, for the time left, and leaves the renewal date as it
is. The charge is the difference between the full amounts at the new and the current seats, prorated to the rest of
the period, with no introductory price:

```csharp
var invoice = ManualBilling.InvoiceAddedUnits(
    subscription, plan, price, quantity: 8, at: now, new AddedUnitsOptions(DueDays: 3) { ApplyAtIssue = false });

ManualBilling.RecordAddedUnitsPayment(subscription, invoice.Value!, 8, amount, "bank transfer", reference, receivedAt);
// or, at zero: ManualBilling.CompleteAddedUnits(subscription, invoice.Value!, 8, now);
```

With 5 seats at 100 a month, adding 3 on day 16 of a 31-day period bills 3 × 100 × 16 / 31 = 154.84. The seats are
held once the invoice is paid, or at once with `ApplyAtIssue`. The overdue clock does not follow this invoice: chase
or void it yourself.

## Changes billed by a provider

A provider that implements `IPaymentPlanChange` moves the subscription at its end, and your subscription follows its
next report. Ask it with the price's provider id and the proration:

```csharp
var change = registry.Resolve<IPaymentPlanChange>(subscription);
var result = await change.Value!.ChangeSubscriptionAsync(new ProviderSubscriptionChange(
    ProviderSubscriptionId: subscription.ProviderSubscriptionId!,
    PriceId: targetPrice.Id,
    ProviderPriceId: targetPrice.ProviderPriceIds[subscription.Provider],
    Quantity: seats,
    Proration: ProviderProration.ChargeNow)
{
    IdempotencyKey = $"change-{changeRequestId}",
}, cancellationToken);
```

| `ProviderProration` | The provider |
| --- | --- |
| `ChargeNow` | applies it now and charges the prorated difference; the change waits for that payment |
| `NextInvoice` | applies it now and adds the difference to the next renewal's invoice |
| `NextPeriod` | applies it at the next renewal, with no proration |

The result's `ProviderChangeStatus`:

| Status | What you do |
| --- | --- |
| `Applied` | Nothing: the subscription event moves your plan and seats. |
| `AwaitingPayment` | Send the subscriber to `PaymentUrl` to pay or confirm; the change lapses unpaid at `EffectiveAt`. |
| `Scheduled` | Show it as pending; it takes effect at `EffectiveAt`. |

A declined payment comes back as a `Conflict` and nothing changes. `CancelPendingChangeAsync` withdraws a change the
provider still holds, and `ProviderSubscriptionState.PendingChange` reports one.

Your subscription follows the price and quantity the provider bills, including a change the subscriber made in the
provider's portal. `ProviderPlanSync.Apply` does it (the Hosting package runs it for you on every event): it finds
your price that lists the provider's price id (`ProviderPlanSync.FindPrice`) and calls `ChangePlan` or
`ChangeQuantity`. The quantity is held as reported, even beyond your price's `MinUnits` or `MaxUnits`, since that is
what the provider bills. A provider price that no price of yours lists is not followed, and
`ProviderPlanSync.CheckFirstReport` refuses a new subscription on one. A reconciliation only reports the difference as
`Drift`, since a move can take features away.

A change the provider has scheduled for the renewal (fewer seats, or another plan) shows before it takes effect:
`ProviderPlanSync.ApplyPending`, run after `Apply` (Hosting does both), calls `ScheduleQuantity` or `ScheduleChange`
from the report's `PendingChange`. A change waiting for a payment is not scheduled; it applies once paid. A change
withdrawn at the provider stays scheduled on your side until the renewal, when the subscription follows what the
provider bills; withdraw it with `ClearPendingChange` when you withdraw it at the provider yourself.

## Introductory prices

`ChangePlan` forfeits what is left of an intro price when leaving the plan, and grants the target price's intro terms
only on a plan the subscription never held (`IsIntroEligible`). It returns true when it granted them.

---

<!-- nav -->

- Previous: [Running it in the background](hosting.md)
- [Documentation home](../README.md)
- Next: [Cancellation](cancellation.md)
