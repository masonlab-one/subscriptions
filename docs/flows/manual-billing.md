# Manual billing

_Step 17 of 21 in the [reading order](../README.md#reading-order)._

For customers who pay by bank transfer, wallet, cash or cheque, with no payment provider. You issue invoices, an
operator records each payment, and the overdue clock handles the ones that never arrive. Everything is in
`ManualBilling` and the `Invoice` and `Payment` entities.

```mermaid
sequenceDiagram
    participant Op as Operator
    participant App as Your app
    participant Engine as Engine
    actor S as Subscriber
    App->>Engine: ManualBilling.InvoiceFirstPeriod
    App->>App: AssignNumber, save, send invoice
    S->>Op: Bank transfer (ref TRX-88231)
    Op->>App: Record payment
    App->>Engine: ManualBilling.RecordPayment
    Engine-->>App: Payment, invoice Paid, subscription Active
    Note over App,Engine: Each period end, the sweep says Renewal
    App->>Engine: ManualBilling.Renew
    Engine-->>App: Next invoice, subscription renewed
```

## First invoice

```csharp
var issued = ManualBilling.InvoiceFirstPeriod(subscription, plan, price, issuedAt: now, dueDays: 7, creditBalance: 0m);
if (!issued.IsSuccess) { return Problem(issued.Error!); }

var invoice = issued.Value!;
invoice.AssignNumber(InvoiceNumber.Format(InvoiceNumber.DefaultPrefix, nextSequence));   // INV-000042
context.Add(invoice);
```

- Allowed for Incomplete, Trialing, Grace and Locked subscriptions; refused for one already running (renew it instead).
- The period runs from `issuedAt` for one interval of the price.
- An intro price is billed (and counted as used) when its subscription has one left; the line shows the discount.
- `creditBalance` is account credit to take off; it adds an `AccountCredit` line.
- One-off prices are refused: they never bill a subscription.

Numbers: `InvoiceNumber.Format(prefix, sequence)` pads to six digits. Keep the sequence in your own table and draw it in
the same transaction, or let the EF Core package do it with `context.AssignInvoiceNumberAsync(invoice, "INV-", ct)`
([EF Core storage](ef-core.md#invoice-numbers)). `AssignNumber` refuses a second number, and the EF Core mapping makes
numbers unique. A prefix is up to 16 characters (`InvoiceNumber.IsValidPrefix`).

### Invoice lines in your own words

Line texts default to English ("Pro (Monthly)", "Account credit", "Introductory price", "Unused time on the previous
plan"). Pass `InvoiceTexts` in any of the option records (`FirstPeriodOptions`, `RenewalOptions`,
`UpgradeInvoiceOptions`, `AddedUnitsOptions`) to write them in the app's language; the charge line is built from the
plan, the price and the units:

```csharp
var texts = new InvoiceTexts
{
    Charge = (plan, price, units) => units is { } n ? $"{plan.Name}, {n} seats" : plan.Name,
    AccountCredit = localizer["AccountCredit"],
};
var invoice = ManualBilling.InvoiceFirstPeriod(subscription, plan, price, now, new FirstPeriodOptions(DueDays: 7) { Texts = texts });
```

## Recording a payment

```csharp
var recorded = ManualBilling.RecordPayment(subscription, invoice, amount: 29m, method: "bank-transfer",
    reference: "TRX-88231", receivedAt: now);
if (recorded.IsSuccess) { context.Add(recorded.Value!); }
```

- The invoice must be open and bill this subscription.
- Partial payments are refused: the amount must cover the total. Record overpayment as account credit yourself.
- The payment moves the subscription for the invoiced period (`SubscriptionLifecycle.Pay`): a first invoice activates
  it (or unlocks a Locked one), a renewal invoice recovers a PastDue one.
- `Payment.Normalize(reference)` (trimmed, upper case) is unique per provider in the EF Core mapping, so the same
  transfer typed twice, as `trx-88231` with a trailing space and as `TRX-88231`, is recorded once.
- An invoice that totals zero (credit or an intro price covered it) has no payment to record: settle it with
  `ManualBilling.SettleZeroTotal(subscription, invoice, now)`, which marks it paid and moves the subscription.
- `withheldAmount` on `Payment.Record` keeps tax withheld at source, where your customers deduct it.
- A payment's amount is positive. Only a provider's order that a discount covered in full is recorded at zero
  (`ProviderPayments.RecordOrder`), so its order id still marks the order as handled; a payment by hand is never zero.
- With the EF Core package, an invoice carries a revision: two payments that race for one open invoice cannot both be
  saved. The second save throws `DbUpdateConcurrencyException`; reload and you will find the invoice paid.

## Renewing

When the sweep reports `Renewal` for a manual subscription:

```csharp
var price = BillingCycle.RenewalBasis(scheduledPrice, currentPrice)!;
var next = ManualBilling.Renew(subscription, plan, price, issuedAt: now, dueDays: 7, creditBalance: balance);
```

`Renew` invoices the next period (from the old `PeriodEnd` to `BillingCycle.NextPeriodEnd`) on the terms of a scheduled
change, applies the change and renews the subscription. A scheduled move to a plan the subscriber never held bills the
first period of that plan's introductory price, and counts it. Access continues while the invoice is open. Only an
Active, non-cancelling subscription renews.

The overload that takes `RenewalOptions` chooses, for each renewal, when the next period starts and what the due days
count from:

```csharp
var next = ManualBilling.Renew(subscription, plan, price, issuedAt: now, new RenewalOptions(DueDays: 7)
{
    Mode = RenewalMode.WhenPaid,              // AtOnce (the default) renews now, as above
    DueFrom = RenewalDueFrom.PeriodStart,     // IssuedAt (the default) counts from issuedAt
    CreditBalance = balance,
    ExtraLines =
    [
        new InvoiceLine(InvoiceLineKind.AddOn, "Extra storage", 1, 5m, 5m),
        new InvoiceLine(InvoiceLineKind.Discount, "Launch coupon", 1, -10m, -10m),
    ],
});
```

`ExtraLines` come after the price's charge and before account credit, and count in the total: a coupon that brings
it to zero renews at once even with `WhenPaid`. Account credit comes only from `CreditBalance`, so an
`UnusedTimeCredit` or `AccountCredit` line is refused.

- `RenewalMode.WhenPaid` issues the invoice and marks the subscription past due instead of renewing it. Recording the
  payment recovers it and starts the next period. The overdue clock then counts from the invoice's due date. Issue
  it at or after the period's end: earlier is refused.
- A renewal that totals zero (credit or an intro price covered it) starts at once in either mode; settle its invoice
  with `SettleZeroTotal`.
- Choose the mode per subscriber: a free renewal, one the provider bills, or a customer you trust can renew at once,
  while others wait for their payment.

## When nobody pays

The sweep watches the oldest open invoice of the current or next period. For a manual subscription PastDue is a
short step: nothing retries a bank transfer, so the overdue clock moves it on to Grace at the next sweep.

| Time | Action | Result |
| --- | --- | --- |
| Due date + `ManualOverdueDays` | `Overdue` | Active becomes PastDue (access still Full) |
| The next sweep (already due) | `Overdue` | PastDue enters Grace for the plan's `GraceDays`, counted from then |
| `GraceEndsAt - GraceEndingNoticeDays` | `GraceEnding` | Send a last reminder |
| `GraceEndsAt` | `GraceEnd` | Locked |

A payment at any point brings it back: `RecordPayment` recovers a PastDue one, and paying the invoice of a Grace or
Locked one starts a new cycle.

## Voiding

`invoice.Void()` closes an open invoice that will never be paid (a mistake, a cancelled order). A voided invoice no
longer counts as overdue.

## Money back

`Plan.MoneyBackDays` is copied onto each invoice (`Invoice.MoneyBackDays`), so you can tell whether a refund request is
still inside the window. Refunds by hand go through the Manual provider; see
[Refunds and disputes](refunds-and-disputes.md).

## Invoices of your own

`ManualBilling` writes subscription invoices for you. For anything else (a one-off purchase, a setup fee, a correction)
issue one directly with `Invoice.Issue(subscriberId, subscriptionId, currency, lines, issuedAt, dueAt, periodStart,
periodEnd, moneyBackDays)`: pass `subscriptionId: null` for a one-off, at least one
[invoice line](plans-and-prices.md#invoice-lines), and number it as above. `invoice.MarkPaid(at)` closes it once a
payment covers it; for subscription invoices prefer `RecordPayment` or `SettleZeroTotal`, which also move the
subscription.

## Moving an online subscriber to manual billing

`subscription.BillManually()` takes a subscription back to the Manual provider, for a customer who switches from card to
bank transfer. It is refused while an online provider still holds a live subscription for it: cancel it there first,
then bill by hand from the next renewal.

---

<!-- nav -->

- Previous: [Cancellation](cancellation.md)
- [Documentation home](../README.md)
- Next: [Refunds and disputes](refunds-and-disputes.md)
