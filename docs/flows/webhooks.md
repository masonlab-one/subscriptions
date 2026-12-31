# Webhooks and provider sync

_Step 11 of 21 in the [reading order](../README.md#reading-order)._

An online provider owns the money and tells you what happened by webhook. The flow is the same for every provider:
verify, store once, map to the engine's terms, apply, mark processed. Polar and Stripe are the providers shipped
today; see [Polar](polar.md) and [Stripe](stripe.md) for their setup.

This page shows each step, for apps that write the loop themselves. The [Hosting](hosting.md) package runs all of it
for you, with retries, an unmatched list, replay and daily reconciliation.

```mermaid
sequenceDiagram
    participant P as Provider
    participant E as Webhook endpoint
    participant I as Inbox (EF Core)
    participant W as Worker
    participant Engine as Engine
    P->>E: POST event (raw body + headers)
    E->>E: VerifyWebhook
    E->>I: ReceiveAsync (null = redelivery)
    E-->>P: 200
    W->>I: Pending rows
    W->>Engine: MapEvent
    W->>P: GetSubscriptionAsync (fresh state)
    W->>Engine: ProviderStateSync.Apply / SubscriptionLifecycle.Pay
    W->>I: ProcessedAt = now
```

## 1. Receive

Read the raw body: the signature covers the exact bytes, so do not let model binding re-serialize it.

```csharp
app.MapPost("/webhooks/polar", async (HttpRequest http, PaymentProviderRegistry registry,
    IDbContextFactory<AppDbContext> contexts, TimeProvider time, CancellationToken ct) =>
{
    using var buffer = new MemoryStream();
    await http.Body.CopyToAsync(buffer, ct);
    var headers = http.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);

    var receiver = registry.Resolve<IPaymentEventReceiver>(PolarOptions.ProviderName).Value!;
    var envelope = receiver.VerifyWebhook(new PaymentWebhookDelivery(headers, buffer.ToArray()));
    if (!envelope.IsSuccess)
    {
        return Results.Unauthorized();
    }

    await contexts.ReceiveAsync(receiver.Name, envelope.Value!, time.GetUtcNow().UtcDateTime, ct);
    return Results.Ok();
});
```

`ReceiveAsync` stores the delivery in its own context and returns null when the same provider event id is already
stored, even when two deliveries race (the unique index decides). Answer 200 either way, so the provider stops retrying.
Keep the endpoint fast: apply the event in a background worker that reads rows with `ProcessedAt == null`.

## 2. Map

```csharp
var facts = receiver.MapEvent(row.ToEnvelope());
```

| `facts.Kind` | Carries | Apply with |
| --- | --- | --- |
| `Subscription` | `Subscription` (a `ProviderSubscriptionState`) | `ProviderStateSync.Apply`, on a fresh read |
| `OrderPaid` | `Order` (`ProviderOrder`) | Record a `Payment`; `SubscriptionLifecycle.Pay` if the period moved |
| `OneOffOrderPaid` | `OneOffOrder` with your `PurchaseId` | Fulfil the purchase |
| `Refund` | `Refund` (`ProviderRefundReport`) | See [Refunds](refunds-and-disputes.md) |
| `Dispute` | `Dispute` (`ProviderDisputeReport`) | See [Refunds and disputes](refunds-and-disputes.md) |
| `Ignored` | nothing | Mark processed |

A malformed body comes back as a `Validation` error: mark the row failed (`Error`, `Attempts`) rather than retrying.

## 3. Find your subscription

Bound subscriptions are found by `Provider` and `ProviderSubscriptionId` (unique in the EF Core mapping). The first
event for a new provider subscription is found by `LocalSubscriptionId`, the id the checkout stamped and the provider
reports back; bind it then:

```csharp
var state = (await receiver.GetSubscriptionAsync(facts.ProviderSubscriptionId!, ct)).Value!;

var subscription = await context.Set<Subscription>().SingleOrDefaultAsync(s =>
    s.Provider == receiver.Name && s.ProviderSubscriptionId == state.SubscriptionId, ct)
    ?? await context.Set<Subscription>().SingleAsync(s => s.Id == state.LocalSubscriptionId, ct);

var price = ProviderPlanSync.FindPrice(await context.Set<Price>().ToListAsync(ct), receiver.Name, state.ProductId);
if (ProviderPlanSync.CheckFirstReport(subscription, price, state) is { } unlinked)
{
    // No price lists the product: mark the row failed, link it with SetProviderPriceIds and process it again.
}

subscription.BindProvider(receiver.Name, state.CustomerId, state.SubscriptionId);
```

## 4. Apply subscription state

Events arrive out of order and get replayed, so apply the state read back from the provider, and skip reports older than
the last one applied:

```csharp
if (!subscription.IsNewerProviderReport(state.ModifiedAt))   // IsSameProviderReport: the same one read again
{
    return;   // older or the same report again
}

var firstReport = subscription.ProviderModifiedAt is null;
var outcome = ProviderStateSync.Apply(subscription, plan, state, ProviderSyncMode.Event, firstReport,
    paymentRefused: hasRefusedOpenInvoice, now);
subscription.RecordProviderReport(state.ModifiedAt);
```

What `Apply` does with the provider's report:

| Provider says | Your subscription |
| --- | --- |
| Ended, yours cancelling | Locked (`CanceledAtPeriodEnd`): the cancellation takes effect, no grace |
| Ended | Active becomes PastDue, then Grace for the plan's `GraceDays` from now; you keep control of the lock |
| Active, first report, other period | `AlignToProvider`: a new cycle on the provider's period, so both renew together |
| Active, later period end | `SubscriptionLifecycle.Pay` (renew, recover or start) |
| Active, not cancelling, yours cancelling | `UndoCancel` |
| Active, cancelling, yours not | `Cancel` |
| PastDue, yours Active | `MarkPastDue` |
| Trialing, yours Incomplete | `StartTrial` with the provider's dates |

The result is a `ProviderSyncOutcome`: `Changed`, `Unchanged` or `Drift`. When you hold an open invoice whose payment
the provider refused, a
paid-looking report restores nothing and comes back as `Drift`, so your own overdue clock decides.

## Reconciliation

Webhooks get lost. Run a periodic job that reads each bound subscription from the provider and applies it with
`ProviderSyncMode.Reconciliation`. In that mode only moves that restore or keep access are applied; anything that would
take access away comes back as `Drift` for an operator to look at, so a provider glitch never locks a paying customer.

## 5. Orders

`OrderPaid` is the money. Record it as a `Payment` against the invoice you keep for that period, with the provider's
order id as `Reference` (unique per provider, so a replay is refused). `NetAmountMinor` is in minor units before tax:
convert with `CurrencyMinorUnits.FromMinor(amount, currency)`. `DiscountAmountMinor` and `IsProrated` explain a lower
amount (an intro price, a coupon, an upgrade). If the order's period ends later than yours, call
`SubscriptionLifecycle.Pay(subscription, order.PaidAt, order.PeriodEnd)`; a period already applied changes nothing.
`ProviderPayments.InvoiceOrder` and `RecordOrder` issue that invoice and record the payment for you (see
[Writing a payment provider](providers.md#turning-orders-into-invoices)).

`OneOffOrderPaid` carries a `ProviderOneOffOrder`: the `OrderId` (use it as the payment's reference), your `PurchaseId`
and `SubscriberId` from checkout, `NetAmountMinor` and `Currency`, `PaidAt`, and what it sold (`ProductId` and
`Quantity`, null when the provider does not say). Find your purchase by `PurchaseId`, check the amount, and fulfil it
once.

## 6. Mark processed

Set `row.ProcessedAt = now` in the same save as your changes. On a failure, raise `Attempts`, keep `Error`, and retry
later; `ProviderUnavailable` means the provider was down and a retry may succeed.

---

<!-- nav -->

- Previous: [Trials](trials.md)
- [Documentation home](../README.md)
- Next: [Entitlements](entitlements.md)
