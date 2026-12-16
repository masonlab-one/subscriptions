# Writing a payment provider

_Step 17 of 18 in the [reading order](../README.md#reading-order)._

Manual and Polar ship with the engine. Another provider (Stripe, Paddle, a local gateway) is a class implementing one or
more role interfaces from `MasonLab.Subscriptions.Application.Interfaces`. The engine and your app talk to every provider
through these roles, so nothing else changes.

| Role | Implement it when the provider | Methods |
| --- | --- | --- |
| `IPaymentProvider` | always (every role extends it) | `Name` |
| `IPaymentCheckout` | hosts a checkout page | `CreateCheckoutAsync`, `CreateOneOffCheckoutAsync`, `GetProductAsync` |
| `IPaymentEventReceiver` | reports by webhook | `VerifyWebhook`, `MapEvent`, `GetSubscriptionAsync` |
| `IPaymentSubscriptionControl` | lets you manage a subscription | `GetPortalLinkAsync`, `SetCancelAtPeriodEndAsync` |
| `IPaymentRefunds` | can refund | `RefundAsync` |

```mermaid
classDiagram
    class IPaymentProvider {
        Name
    }
    IPaymentProvider <|-- IPaymentCheckout
    IPaymentProvider <|-- IPaymentEventReceiver
    IPaymentProvider <|-- IPaymentSubscriptionControl
    IPaymentProvider <|-- IPaymentRefunds
    IPaymentRefunds <|.. ManualPaymentProvider
    IPaymentCheckout <|.. PolarPaymentProvider
    IPaymentEventReceiver <|.. PolarPaymentProvider
    IPaymentSubscriptionControl <|.. PolarPaymentProvider
    IPaymentRefunds <|.. PolarPaymentProvider
```

## Rules every provider follows

- **Name**: 1 to 64 letters, digits, `-` or `_` (`PaymentProviders.IsValidName`), unique in the registry and stable
  forever, since subscriptions, prices, payments and webhook rows store it. Expose it as a constant.
- **No exceptions for the provider's answers.** Return `Result<T>` or `SubscriptionError`:
  `ProviderUnavailable` (down, throttled, timeout: a retry may work), `ProviderSetup` (bad credentials or scopes),
  `Conflict` (refused, with `FieldErrors`), `NotFound`. Throw only for null arguments.
- **No retries of non-idempotent calls.** Retry a POST only when the provider supports idempotency keys.
- **Bound every call** with a timeout, and take time from an injected `TimeProvider`.
- **Amounts** come back in minor units (`long`), as the provider reports them, with the currency.
- **Stamp your ids** (`SubscriberId`, `SubscriptionId`, `PriceId`, `PurchaseId`) into the provider's metadata on checkout,
  so events find their records without a lookup table.

## Mapping events

`VerifyWebhook` checks the signature over the raw body and returns a `PaymentWebhookEnvelope` (the provider's event id,
type and payload). `MapEvent` turns it into `PaymentEventFacts`:

| Kind | Fill |
| --- | --- |
| `Subscription` | `ProviderSubscriptionId`, `SubscriberId`, `Subscription` (`ProviderSubscriptionState`) |
| `OrderPaid` | `Order` (`ProviderOrder`), with `DiscountAmountMinor` and `IsProrated` when they apply |
| `OneOffOrderPaid` | `OneOffOrder` with the `PurchaseId` you stamped |
| `Refund` | `Refund` (`ProviderRefundReport`) |
| `Dispute` | `Dispute` (`ProviderDisputeReport`) |
| `Ignored` | `PaymentEventFacts.Ignored` for anything the engine does not follow |

`ProviderSubscriptionState.ModifiedAt` must be the provider's own last-modified instant: it is how out-of-order events
are ordered. Map statuses onto `ProviderStatus`, and set `Ended` when the provider will never bill it again.
`GetSubscriptionAsync` returns the same record read fresh, because the payload of an old event may be stale.

## Turning orders into invoices

`ProviderPayments` keeps your invoices and payments in step with the provider, one invoice per paid order:

```csharp
var invoice = ProviderPayments.InvoiceOrder(order, subscription, plan);            // one line, the provider's discount shown
var payment = ProviderPayments.RecordOrder(order, invoice.Value!, provider, "card"); // marks the invoice paid
```

`RecordOrder` refuses an order in another currency or one that paid less than the invoice total, unless the provider's
discount covers the gap or the order is prorated (`IsProrated`, a mid-period change). `CheckOrder(order, invoice)`
runs that check alone, against an invoice you issued yourself, and `DiscountTaken(order, invoice)` says how much of the
discount the invoice needed. Neither moves the subscription: the provider's subscription event does that.

For a reported refund, `CheckRefund(refund, payment)` confirms it is for the payment's order, in its currency, and no
more than was paid.

## Registering

```csharp
services.AddHttpClient<AcmePaymentProvider>();
services.AddTransient<IPaymentProvider>(sp => sp.GetRequiredService<AcmePaymentProvider>());
services.AddSingleton(sp => new PaymentProviderRegistry(sp.GetServices<IPaymentProvider>()));
```

The registry refuses two providers with one name. Look providers up by role:
`registry.Resolve<IPaymentRefunds>(subscription)` uses the provider the subscription is billed by, and
`ResolveCheckout(subscription)` falls back to the only online checkout when the subscription is still manual.

## Testing

Point the provider's `HttpClient` at a fake handler and assert on requests and mapped results. Cover a signature that
does not verify, a timestamp outside the window, each status, an unknown event type, a 429 or 5xx
(`ProviderUnavailable`) and a 401 or 403 (`ProviderSetup`).

---

<!-- nav -->

- Previous: [Refunds and disputes](refunds-and-disputes.md)
- [Documentation home](../README.md)
- Next: [Troubleshooting](../troubleshooting.md)
