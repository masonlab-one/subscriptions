# Running it in the background

_Step 14 of 21 in the [reading order](../README.md#reading-order)._

The [webhook](webhooks.md) and [sweep](renewals-and-sweep.md) pages show the loops your app would otherwise write
itself. `MasonLab.Subscriptions.Hosting` ships those loops on the EF Core tables: it stores and processes webhook
deliveries with retries, keeps a list of the ones that did not match for staff to replay, sweeps due subscriptions,
reconciles with each provider once a day, and stops calling a provider that is down.

Every piece is one unit of work that is safe to run twice. Run them from the package's built-in worker, or from your
own queue and scheduler. The package depends on EF Core and the `Microsoft.Extensions` abstractions only.

```bash
dotnet add package MasonLab.Subscriptions.Hosting
```

## Register it

```csharp
services.AddDbContextFactory<AppDbContext>(o => o.UseNpgsql(connectionString).UseSubscriptions());
services.AddOptions<PolarOptions>().BindConfiguration("Polar");
services.AddPolarPayments();

services.AddSubscriptionHosting<AppDbContext>(o =>
    {
        o.LostDisputePolicy = LostDisputePolicy.Lock;
        o.InvoiceNumberPrefix = "INV-";
    })
    .AddWorker();   // leave out when your own queue and scheduler run the steps
```

`AddSubscriptionHosting` registers everything but runs nothing. `AddWorker` adds a hosted service that processes due
webhook deliveries every 5 seconds, sweeps every minute and reconciles at 04:00 UTC. Several servers can run it at
once: deliveries and subscriptions are claimed with a lease, so no two workers take the same one.

```mermaid
flowchart LR
    P[Provider] -->|POST| E[Your endpoint]
    E --> R[WebhookReceiver]
    R -->|store once| I[(Inbox)]
    R --> D[Dispatcher]
    D --> W[WebhookProcessor]
    W -->|read back| P
    W --> A[Applier]
    A --> DB[(Subscriptions, invoices, payments)]
    S[Sweep runner] --> DB
    C[Reconcile runner] -->|read back| P
    C --> DB
```

## Receive webhooks

The endpoint verifies, stores and answers at once. Processing happens later.

```csharp
app.MapPost("/webhooks/polar", async (HttpRequest http, WebhookReceiver receiver, CancellationToken ct) =>
{
    using var buffer = new MemoryStream();
    await http.Body.CopyToAsync(buffer, ct);
    var headers = http.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);

    var receipt = await receiver.ReceiveAsync(PaymentProviders.Polar, new PaymentWebhookDelivery(headers, buffer.ToArray()), ct);
    return receipt.IsSuccess ? Results.Ok() : Results.Unauthorized();
});
```

`ReceiveAsync` returns `WebhookReceipt.Accepted` for a new delivery and `Duplicate` for a redelivery: answer success
for both, so the provider stops retrying. A failure means an unknown provider or a signature that did not verify.

## What processing does

`WebhookProcessor.ProcessAsync(id)` claims the delivery, maps it with the provider (`MapEventAsync`, then lets a
provider that implements `IPaymentEventResolver` complete it), reads the subscription back from the provider when the
event names one (events arrive out of order, so it applies what the provider says now), applies it in one save, tells
a provider that implements `IPaymentEventConfirmation` (an app store acknowledging the purchase; a failure is retried,
and the applier skips what it already applied), and records the outcome on the row.

| Event kind | What the default applier does |
| --- | --- |
| `Subscription` | Finds the subscription by provider id, or by the id the checkout stamped and binds it; fails a new one whose product is linked to no price; skips a report older than the last one applied; follows a price or seat change and schedules one the provider holds for the renewal (`ProviderPlanSync.Apply`, `ApplyPending`); `ProviderStateSync.Apply`; schedules the next review |
| `OrderPaid` | Skips an order already recorded; fails a new subscription's order when its product is linked to no price; finds or issues the invoice for the order's period and numbers it; records the payment (or settles a zero total); moves the period on; applies the read-back state |
| `Dispute` | `Open` marks the payment disputed, `Won` clears it, `Lost` marks it `DisputeLost` and applies `LostDisputePolicy` |
| `Refund`, `OneOffOrderPaid` | Nothing: register a consumer for them (see below). Without one the delivery is `Failed` with a note, so it shows in the list and can be replayed once you add one |
| `Ignored` | Recorded as `Ignored` |

| Outcome | Meaning | Next |
| --- | --- | --- |
| `Applied` | Done | Nothing |
| `Ignored` | An event type the engine does not act on | Nothing |
| `Unmatched` | No local subscription or payment matches | Staff fix the cause and replay |
| `Pending` with `NextAttemptAt` | A failure that may pass: the provider was down, a concurrent save | Retried after 1, 5 and 30 seconds |
| `Failed` | Retries ran out, or the event can never apply | Staff replay it |

A provider's `Retry-After` pushes a retry later than the delay. While a provider is down (`ProviderHealth`), processing
and reconciliation wait instead of calling it again.

## The staff list and replay

```csharp
var inbox = scope.ServiceProvider.GetRequiredService<IWebhookInbox>();
var unmatched = await inbox.ListAsync(WebhookOutcome.Unmatched, skip: 0, take: 50, ct);

var processor = scope.ServiceProvider.GetRequiredService<WebhookProcessor>();
await processor.ReplayAsync(unmatched[0].Id, ct);   // pending again, and dispatched
```

Each entry carries the provider, the event, when it arrived, how many attempts it took and the last error.

## Run it from your own queue

Leave out `AddWorker` and call the units of work from your own handlers and schedules:

| Unit | Call it | Safe to run twice because |
| --- | --- | --- |
| Process one delivery | `WebhookProcessor.ProcessAsync(id)` from a message handler | Only a pending, unclaimed delivery is claimed |
| Requeue lost deliveries | `WebhookProcessor.RequeueStaleAsync()` on a schedule | It only dispatches; the claim decides |
| Claim due subscriptions | `ISubscriptionSweepRunner.ClaimDueAsync()` on a schedule | One statement claims, with a lease |
| Sweep one subscription | `ISubscriptionSweepRunner.SweepAsync(id)` from a message handler | The due action is worked out again from the saved state |
| Reconcile one subscription | `IProviderReconcileRunner.ReconcileAsync(id)` | Reconciliation only restores access |
| Reconcile everything | `IProviderReconcileRunner.RunAsync()` daily | As above, page by page |

Hand deliveries to your queue with a dispatcher, so the receiver and retries reach it:

```csharp
public sealed class QueueDispatcher(IMessageBus bus) : IWebhookDispatcher
{
    public ValueTask DispatchAsync(Guid eventId, DateTime? notBefore, CancellationToken cancellationToken = default) =>
        bus.ScheduleAsync(new ProcessWebhook(eventId), notBefore, cancellationToken);
}

services.AddSubscriptionHosting<AppDbContext>().UseDispatcher<QueueDispatcher>();
```

`IMessageBus` and `ProcessWebhook` stand for your own queue's types. Its handler calls
`processor.ProcessAsync(message.EventId, ct)`.

## Swap the parts

| Part | Default | Replace with |
| --- | --- | --- |
| `IWebhookInbox` | The EF Core webhook table | `UseInbox<T>()`, to keep deliveries in your own table |
| `IWebhookDispatcher` | Nothing (the worker polls) | `UseDispatcher<T>()` |
| `IProviderEventApplier` | The EF Core tables | `UseApplier<T>()`, to apply events to your own records |
| `ISubscriptionNotifier` | Sends nothing | `UseNotifier<T>()`, for trial-ending, grace-ending and renewal reminders |
| `IProviderEventConsumer` | None | `AddEventConsumer<T>()`: takes a kind (refunds, one-off orders), or takes over one the applier handles; the first that accepts a kind wins |
| `IReconcileStep` | None | `AddReconcileStep<T>()`: extra work for the daily run |

A notifier should write the reminder to your own outbox rather than send mail inline: the sweep saves after it returns.

```csharp
public sealed class RefundRecorder(IDbContextFactory<AppDbContext> contexts) : IProviderEventConsumer
{
    public bool Accepts(PaymentEventKind kind) => kind == PaymentEventKind.Refund;

    public async Task<WebhookApplyResult> ConsumeAsync(ProviderEvent providerEvent, CancellationToken cancellationToken = default)
    {
        var refund = providerEvent.Facts.Refund!;
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        // Find the payment by refund.OrderId, check it with ProviderPayments.CheckRefund, record the refund once.
        await context.SaveChangesAsync(cancellationToken);
        return WebhookApplyResult.Applied;
    }
}
```

## The sweep

`ISubscriptionSweepRunner` does what [Renewals and the sweep](renewals-and-sweep.md) describes:

- Trial ends, cancellations at period end, overdue invoices, grace ends and contract ends go through `SubscriptionSweep`.
- Manual subscriptions are renewed with `ManualBilling.Renew`, and the invoice gets the next number.
- Reminders go to the notifier.
- A provider-billed subscription that reaches its period end waits for the provider's order. The sweep looks again
  after `ProviderRenewalRecheck` (an hour), not on every run.

## Reconciliation

The daily run first dispatches deliveries pending longer than `StaleAfter` (15 minutes). Then, for a provider that
implements `IPaymentCustomerSubscriptions`, it looks for subscriptions still waiting for their first payment (created
within `RecoverFirstPaymentsWithin`, 7 days): when the provider lists one for the subscriber carrying the subscription's
own id, every webhook for it was lost, so it binds it (`ReconcileReport.Recovered`). It then reads every bound
provider subscription back and applies it in `Reconciliation` mode: moves that restore or keep access are applied,
and anything that would take access away, or a different price or seat count, is logged as drift for an operator.
Last, it runs the reconcile steps.
`ReconcileReport` counts what it did.

## Lost disputes

| `LostDisputePolicy` | The payment | The subscription |
| --- | --- | --- |
| `Flag` (default) | `DisputeLost`, raises `PaymentDisputeLost` | Unchanged: an operator decides |
| `Lock` | As above | Locked (`LockReason.DisputeLost`) until it is paid or unlocked |
| `End` | As above | Ended |

## Invoice numbers

Invoices hosting issues are numbered from a counter in the `invoice_sequences` table, drawn in the same save as the
invoice. Your own code can use the same counter:

```csharp
await context.AssignInvoiceNumberAsync(invoice, "INV-", ct);   // INV-000042
context.Add(invoice);
await context.SaveChangesAsync(ct);
```

When two saves draw the same number, the second throws `DbUpdateConcurrencyException` (or `DbUpdateException` the
first time a prefix is used): run the unit of work again. Hosting does that through its retries.

## Options

| Option | Default | What it sets |
| --- | --- | --- |
| `WebhookLease` | 10 minutes | How long a worker holds a delivery |
| `RetryDelays` | 1, 5, 30 seconds | Waits between retries; then `Failed` |
| `StaleAfter` | 15 minutes | When a pending delivery is dispatched again |
| `ProviderCooldown` | 30 seconds | How long a provider is left alone without a `Retry-After` |
| `BatchSize` | 100 | Rows per sweep, reconcile or polling batch |
| `RecoverFirstPaymentsWithin` | 7 days | How far back reconciliation looks for first payments whose webhooks were lost; zero turns it off |
| `SweepLease` | 5 minutes | How long the sweep holds a subscription |
| `ProviderRenewalRecheck` | 1 hour | When to look again at a provider renewal not yet paid |
| `Dials` | `BillingDials.Defaults` | Notice and overdue days |
| `ManualInvoiceDueDays` | 7 | Days a manual renewal invoice has before it is due |
| `InvoiceNumberPrefix` | `INV-` | Prefix for numbers hosting draws |
| `ProviderPaymentMethod` | `provider` | The method recorded on a provider's payment |
| `LostDisputePolicy` | `Flag` | See above |
| `PollInterval`, `SweepInterval`, `ReconcileTimeOfDay` | 5 seconds, 1 minute, 04:00 UTC | Built-in worker only |

## Link your products before 0.8

From 0.8.0, a new subscription is activated only when one of your prices lists the product the provider reports (for
Stripe, the price). Otherwise its deliveries are `Failed` with "is linked to no price", and the customer, who has
already paid, waits until you link the product and replay them. Before you upgrade, list the prices you sell that have
no link:

```csharp
var prices = await context.Set<Price>().Where(p => !p.IsArchived).ToListAsync(ct);
var unlinked = prices.Where(p => !p.ProviderPriceIds.ContainsKey(PaymentProviders.Polar)).ToList(); // or PaymentProviders.Stripe
```

Link each one that you sell through that provider with
[`SetProviderPriceIds`](plans-and-prices.md#linking-prices-to-a-provider) and save it. If your checkout takes the
provider's id from somewhere else, such as configuration, check that the same id is on the price: ids are compared
exactly.

If a delivery still fails this way, link the product it names, then replay every failed delivery of that subscription
([the staff list and replay](#the-staff-list-and-replay)); they are not retried on their own. Active subscriptions that
already follow their provider keep renewing, linked or not.

## Database changes

Hosting needs two things from the EF Core package, added in 0.3.0. Add a migration after upgrading:

- Three columns on the webhook table: `Outcome` (a string), `ClaimedUntil` and `NextAttemptAt`. Give `Outcome` the
  default `Pending`. Rows with a `ProcessedAt` are never picked up again; set their `Outcome` to `Applied` in the
  migration so the staff list reads right.
- A table `invoice_sequences` (`Prefix`, `Next`). Start `Next` after your highest existing number for the prefix.

---

<!-- nav -->

- Previous: [Renewals and the sweep](renewals-and-sweep.md)
- [Documentation home](../README.md)
- Next: [Plan changes](plan-changes.md)
