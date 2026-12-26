# Refunds and disputes

_Step 18 of 20 in the [reading order](../README.md#reading-order)._

Money can go back two ways: you refund it, or the payer's bank takes it back in a dispute (a chargeback). The engine
records both on the `Payment`; whether the subscription keeps its access is your decision.

## Refunding

`IPaymentRefunds.RefundAsync` is implemented by Polar and Stripe (through their APIs) and by the Manual provider
(money you paid back by hand).

```csharp
var refunds = registry.Resolve<IPaymentRefunds>(payment.Provider);
var request = new ProviderRefundRequest(
    PaymentReference: payment.Reference,     // the provider's order id, or your receipt reference
    Amount: 29m,
    Currency: payment.Currency,
    Reason: "Requested within the money-back window");

var refund = await refunds.Value!.RefundAsync(request, ct);
// refund.Value is a ProviderRefund: Status (a RefundStatus: Pending, Succeeded, Failed or Canceled), and
// RefundId when the provider issues one.
```

- **Manual**: set `PayoutReference` to the transfer or receipt you paid the money back under; without it the refund is
  refused (`Validation`). It succeeds at once.
- **Polar**: the refund is usually `Pending` at first. Polar then sends `refund.created` and `refund.updated` webhooks,
  mapped to `PaymentEventKind.Refund` with a `ProviderRefundReport` (amount in minor units, status, order id).
  `ProviderPayments.CheckRefund(report, payment)` confirms it matches the payment's order and currency and is no more
  than was paid.
- Polar refunds are POSTs and are never retried: check the result before trying again, or the money goes back twice.
- **Stripe**: the refund is usually `Pending` at first, then `refund.updated` reports it. Stripe refunds carry an
  idempotency key: set `IdempotencyKey` from your own request id, so a repeated request refunds once. A refund or
  dispute names the payment; `ResolveAsync` swaps in the invoice id, the order your payment was recorded under.

Use `Invoice.MoneyBackDays` and the payment's `ReceivedAt` to decide whether a request is inside the window.

## What happens to the subscription

The engine does not decide this for you. Common choices:

| Situation | Typical action |
| --- | --- |
| Full refund of the current period | `subscription.End()` (and end it at the provider), or `Cancel` so it ends at period end |
| Partial refund, goodwill | Nothing |
| Refund of a mid-period upgrade | `ScheduleChange` back to the old price, or leave it |

```mermaid
flowchart LR
    req[Refund request] --> win{Inside MoneyBackDays?}
    win -->|no| decline[Decline or goodwill]
    win -->|yes| call[RefundAsync] --> st{Status}
    st -->|Succeeded| access[Decide access: End / Cancel / nothing]
    st -->|Pending| wait[Wait for the refund webhook]
    st -->|Failed| retry[Tell an operator]
```

## Disputes

A payment's `Status` is a `PaymentStatus`: `Received`, `Disputed` while a chargeback is open, or `DisputeLost` once
the payer won it.

A dispute arrives as `PaymentEventKind.Dispute` with a `ProviderDisputeReport` (order id, amount, outcome `Open`,
`Lost` or `Won`). Find the payment by the order id (record Polar payments with the order id as `Reference`, as
the webhooks page does) and:

```csharp
switch (facts.Dispute!.Outcome)
{
    case DisputeOutcome.Open:
        payment.MarkDisputed(facts.Dispute.At);
        break;
    case DisputeOutcome.Won:
        payment.ClearDispute();
        break;
    case DisputeOutcome.Lost:
        // The money is gone: mark it, then decide what the subscription does.
        payment.MarkDisputeLost(facts.Dispute.At);
        subscription.Lock(LockReason.DisputeLost);   // or subscription.End(), or leave it to an operator
        break;
}
```

`MarkDisputeLost` raises `PaymentDisputeLost` and keeps the time the dispute was opened; a dispute reported only once
settled is opened and lost in one step. `Lock(LockReason.DisputeLost)` works from Active, PastDue and Grace, and
leaves the provider's status as it was. The [Hosting](hosting.md#lost-disputes) package does all of this with a
`LostDisputePolicy` setting: `Flag` (mark only, the default), `Lock` or `End`.

`MarkDisputed` refuses a payment already disputed, `ClearDispute` one that is not, and `MarkDisputeLost` one already
lost, so a replayed webhook changes
nothing. Polar reports a refund it issued to prevent a dispute as an ordinary refund, not a dispute.

---

<!-- nav -->

- Previous: [Manual billing](manual-billing.md)
- [Documentation home](../README.md)
- Next: [Writing a payment provider](providers.md)
