# Subscription lifecycle

_Step 3 of 20 in the [reading order](../README.md#reading-order)._

A `Subscription` is a state machine. Each edge is a method that returns `null` when it moved and a `SubscriptionError`
(code `Conflict` or `Validation`) when it did not; a refused edge changes nothing. Every edge that moves also sets
`ProviderStatus` and `AccessState`, clears `GraceEndsAt` and bumps `EntitlementVersion`.

## States

`Subscription.State` is a `SubscriptionState`:

| State | Access | Meaning |
| --- | --- | --- |
| `Incomplete` | Locked | Created, nothing paid and no trial yet. |
| `Trialing` | Full | In a trial; `PeriodEnd` is the trial end. |
| `Active` | Full | A paid period is running. May be cancelling (`CancelAtPeriodEnd`). |
| `PastDue` | Full | A renewal payment failed or an invoice is overdue; retries or reminders are running. |
| `Grace` | Grace | Payment ran out; access continues until `GraceEndsAt`. Show a "pay now" banner. |
| `Locked` | Locked | No access. Ended, lapsed, cancelled at period end, or a contract term ran out. |

`Subscription.AccessFor(state)` gives the same mapping. `BillingCycle.PromptFor(accessState, billingMode)` returns a
`BillingPrompt` saying what to ask the subscriber for: `None` while access is `Full`, `ContactOperator` when a contract
has locked, else `Payment`.

A locked subscription records why in `LockReason`: `GraceEnded` (no payment by the end of grace),
`CanceledAtPeriodEnd` (a cancellation took effect), `ContractTermEnded` or `DisputeLost` (the payer won a dispute and
the app locks on that).

## Edges

```mermaid
stateDiagram-v2
    [*] --> Incomplete
    Incomplete --> Trialing: StartTrial
    Incomplete --> Active: Activate
    Trialing --> Active: Activate
    Grace --> Active: Activate
    Active --> PastDue: MarkPastDue
    PastDue --> Active: Recover
    Trialing --> Grace: EnterGrace
    PastDue --> Grace: EnterGrace
    Grace --> Locked: Lock(GraceEnded)
    Active --> Locked: Lock(CanceledAtPeriodEnd)
    Active --> Locked: Lock(ContractTermEnded)
    PastDue --> Locked: Lock(ContractTermEnded)
    Grace --> Locked: Lock(ContractTermEnded)
    Locked --> Active: Unlock
    Incomplete --> Locked: End
    Trialing --> Locked: End
    Active --> Locked: End
    PastDue --> Locked: End
    Grace --> Locked: End
```

Edges that stay in the same state:

| Edge | Allowed in | What it does |
| --- | --- | --- |
| `Cancel(requestedAt, reason?, note?)` | Active (not cancelling), Incomplete | Active: sets `CancelAtPeriodEnd`, records reason and note, drops any scheduled change. Incomplete: ends it now. |
| `UndoCancel()` | Active (cancelling) | Clears the cancellation, its reason and note. |
| `Renew(periodEnd)` | Active (not cancelling) | Moves to the next period, from the old `PeriodEnd` to `periodEnd`. |
| `RestartCycle(periodStart, periodEnd)` | Active | Starts a new cycle on an upgrade day; withdraws a pending cancellation. |
| `ExtendTrial(trialEndsAt)` | Trialing | Moves the trial end later. |

Rules worth knowing:

- `Lock(CanceledAtPeriodEnd)` only works when `CancelAtPeriodEnd` is set, and `Lock(ContractTermEnded)` only when a
  contract term is set (`SetContractTerm`).
- `Lock` and `End` forfeit what is left of an introductory price: a lapsed subscriber comes back on full prices.
- `End` also clears a pending cancellation and any scheduled change. Keep the object for the books; it is not deleted.
- `Activate` from Grace and `Unlock` drop a pending cancellation, because the subscriber just paid for a new term.
- Every period must end after it starts, or the edge is refused with `Validation`.

## Cycles and the billing anchor

`CycleId` counts paid cycles. `Activate`, `Unlock` and `RestartCycle` start a new one; `Renew` continues it.
`BillingAnchor` is the instant the monthly or yearly grid is counted from, so a subscription that started on 31 January
renews on 28 February and then on 31 March, not on the 28th forever:

```csharp
var nextEnd = BillingCycle.NextPeriodEnd(subscription, BillingInterval.Monthly);
```

## Composed transitions

You rarely call the edges one by one. `SubscriptionLifecycle` picks the right ones for an event:

| Method | Use it when | What it does |
| --- | --- | --- |
| `Pay(subscription, paidAt, periodEnd)` | A period was paid | PastDue: `Recover`, then `Renew` if the period is later. Active: `Renew` if later, else nothing (a replay). Locked: `Unlock`. Anything else: `Activate`. |
| `PayUpgrade(subscription, periodStart, periodEnd)` | An upgrade was paid | PastDue: `Recover` + `RestartCycle`. Active: `RestartCycle`. Otherwise start or unlock. |
| `AlignToProvider(subscription, periodStart, periodEnd)` | A provider's first report | Same as `PayUpgrade`, so both sides renew on the same day. |
| `EnterGrace(subscription, plan, from)` | Payment ran out | Grace until `from + plan.GraceDays`. |

`BillingCycle.StepFor(subscription, paidPeriodEnd)` returns the `PaymentStep` a payment would take: `Start`, `Renew`,
`Recover` or `None`.

## Domain events

`Subscription`, `Invoice` and `Payment` derive from `AggregateEntity` and raise a domain event on every change that
succeeds; a refused change raises none. Read them from `DomainEvents` after saving, hand them to your own dispatcher
(an outbox, a message bus or plain handlers) and call `ClearDomainEvents()`.

| Raised by | Events |
| --- | --- |
| `Subscription` | `SubscriptionTrialStarted`, `SubscriptionTrialExtended`, `SubscriptionActivated`, `SubscriptionRenewed`, `SubscriptionCycleRestarted`, `SubscriptionPastDue`, `SubscriptionRecovered`, `SubscriptionGraceEntered`, `SubscriptionLocked`, `SubscriptionUnlocked`, `SubscriptionCancelScheduled`, `SubscriptionCancelUndone`, `SubscriptionEnded`, `SubscriptionPlanChanged` |
| `Invoice` | `InvoiceIssued` (when numbered), `InvoicePaid`, `InvoiceVoided` |
| `Payment` | `PaymentRecorded`, `PaymentDisputed`, `PaymentDisputeCleared` |

Every event carries the subscriber id, so a handler can route it without loading the record. Transitions that move
from one state to another also carry `PreviousState`.

```csharp
await context.SaveChangesAsync(ct);
foreach (var domainEvent in subscription.DomainEvents)
{
    await dispatcher.PublishAsync(domainEvent, ct);   // your own dispatcher
}

subscription.ClearDomainEvents();
```

## Entitlement version

`EntitlementVersion` rises on every change that can change what the subscriber may use. Put it in your cache key for
resolved entitlements (see [Entitlements](entitlements.md)).
Call `TouchEntitlements()` when something outside the state machine changes them, such as an add-on you track yourself.

---

<!-- nav -->

- Previous: [Concepts](concepts.md)
- [Documentation home](../README.md)
- Next: [EF Core storage](ef-core.md)
