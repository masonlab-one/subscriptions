# Cancellation

_Step 14 of 18 in the [reading order](../README.md#reading-order)._

There are two ways a subscription stops: the subscriber cancels and keeps access until the period they paid for ends,
or it is ended now.

```mermaid
stateDiagram-v2
    state "Active (CancelAtPeriodEnd)" as Cancelling
    Active --> Cancelling: Cancel
    Cancelling --> Active: UndoCancel
    Cancelling --> Locked: PeriodEndCancel (sweep)
    Incomplete --> Locked: Cancel (ends now)
    Active --> Locked: End
```

## Cancel at period end

```csharp
if (subscription.Cancel(now, CancellationReason.TooExpensive, note: "Moving to a cheaper tool") is { } refused)
{
    return Problem(refused);
}
```

- Only an Active subscription that is not already cancelling can cancel. Access stays `Full`.
- The reason, note and `CancelRequestedAt` are kept for your churn reports. A note without a reason counts as `Other`.
- A scheduled plan or seat change is dropped: there is no renewal for it.
- Plan changes are refused while cancelling (`ChangeWhileCancelling`).
- At `PeriodEnd` the sweep's `PeriodEndCancel` action locks it (`Lock(CanceledAtPeriodEnd)`) and forfeits any intro
  price left.

With a provider, tell the provider too, or it will keep charging:

```csharp
var control = registry.Resolve<IPaymentSubscriptionControl>(subscription);
if (control.IsSuccess && subscription.ProviderSubscriptionId is { } id)
{
    await control.Value!.SetCancelAtPeriodEndAsync(id, cancel: true, ct);
}
```

A subscriber who cancels in the provider's own portal is picked up from the provider's report: provider sync calls
`Cancel` when the provider says `CancelAtPeriodEnd` (see
[Webhooks](webhooks.md)).

## Undo

`UndoCancel()` clears the cancellation, reason and note, before the period ends. With a provider, call
`SetCancelAtPeriodEndAsync(id, cancel: false)` as well. Paying for an upgrade (`RestartCycle`), unlocking or
re-activating a lapsed subscription also withdraws a pending cancellation, because the subscriber just paid.

## Cancel before paying

`Cancel` on an `Incomplete` subscription ends it at once: there is no paid period to run out.

## End now

`End()` locks a subscription from any state but Locked: the account was closed, the subscriber was removed, or you
refunded the whole period. It clears a pending cancellation and scheduled changes and forfeits any intro price. The
object stays for the books; it is not deleted. A provider subscription must be ended at the provider as well.

## Contracts

A contract subscription with `SetContractTerm(termEnd)` locks at its term end with `Lock(ContractTermEnded)` (the
sweep's `ContractTermEnd` action), from Active, PastDue or Grace. `BillingCycle.PromptFor` then asks the subscriber to
contact you rather than to pay.

## Coming back

A Locked subscription returns with any payment: `SubscriptionLifecycle.Pay` calls `Unlock` and starts a new cycle. It
comes back on full prices; an intro price is given once per plan.

---

<!-- nav -->

- Previous: [Plan changes](plan-changes.md)
- [Documentation home](../README.md)
- Next: [Manual billing](manual-billing.md)
