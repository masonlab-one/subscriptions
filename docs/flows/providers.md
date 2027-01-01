# Writing a payment provider

_Step 19 of 21 in the [reading order](../README.md#reading-order)._

Manual, Polar and Stripe ship with the engine. Another provider (Paddle, a local gateway) is a class implementing one or
more role interfaces from `MasonLab.Subscriptions.Application.Interfaces`. The engine and your app talk to every provider
through these roles, so nothing else changes.

| Role | Implement it when the provider | Methods |
| --- | --- | --- |
| `IPaymentProvider` | always (every role extends it) | `Name` |
| `IPaymentCheckout` | hosts a checkout page | `CreateCheckoutAsync`, `CreateOneOffCheckoutAsync`, `GetProductAsync` |
| `IPaymentProducts` | can read the products it sells, checkout or not | `GetProductAsync` |
| `IPaymentEventReceiver` | reports by webhook | `VerifyWebhook`, `MapEvent`, `GetSubscriptionAsync`; override `VerifyWebhookAsync` or `MapEventAsync` when either needs a call |
| `IPaymentSubscriptionControl` | lets you manage a subscription | `GetPortalLinkAsync`, `SetCancelAtPeriodEndAsync` |
| `IPaymentSubscriptionEnding` | can end a running subscription for good | `CanEndAsync`, `EndAsync` |
| `IPaymentPlanChange` | changes price or seats on a running subscription | `ChangeSubscriptionAsync`, `CancelPendingChangeAsync` |
| `IPaymentEventResolver` | needs a call back to complete an event | `ResolveAsync` |
| `IPaymentCustomerSubscriptions` | can list what one subscriber holds | `ListCustomerSubscriptionsAsync` |
| `IPaymentSubscriptionDiscounts` | can set or remove the discount on a running subscription | `SetSubscriptionDiscountAsync` |
| `IPaymentEventConfirmation` | must hear that an event was applied (an app store acknowledging a purchase) | `ConfirmAsync` |
| `IPaymentStorePurchases` | is an app store: the purchase happens in the app | `ConfirmPurchaseAsync`, `RestorePurchasesAsync` |
| `IPaymentStoreRestore` | is an app store that restores every purchase, ended and one-off included | `RestoreAllAsync` |
| `IPaymentRefunds` | can refund | `RefundAsync` |

```mermaid
classDiagram
    class IPaymentProvider {
        Name
    }
    IPaymentProvider <|-- IPaymentCheckout
    IPaymentProvider <|-- IPaymentProducts
    IPaymentProvider <|-- IPaymentEventReceiver
    IPaymentProvider <|-- IPaymentSubscriptionControl
    IPaymentProvider <|-- IPaymentSubscriptionEnding
    IPaymentProvider <|-- IPaymentPlanChange
    IPaymentProvider <|-- IPaymentEventResolver
    IPaymentProvider <|-- IPaymentEventConfirmation
    IPaymentProvider <|-- IPaymentCustomerSubscriptions
    IPaymentProvider <|-- IPaymentSubscriptionDiscounts
    IPaymentProvider <|-- IPaymentStorePurchases
    IPaymentProvider <|-- IPaymentStoreRestore
    IPaymentProvider <|-- IPaymentRefunds
    IPaymentRefunds <|.. ManualPaymentProvider
    IPaymentCheckout <|.. PolarPaymentProvider
    IPaymentProducts <|.. PolarPaymentProvider
    IPaymentEventReceiver <|.. PolarPaymentProvider
    IPaymentSubscriptionControl <|.. PolarPaymentProvider
    IPaymentSubscriptionEnding <|.. PolarPaymentProvider
    IPaymentPlanChange <|.. PolarPaymentProvider
    IPaymentRefunds <|.. PolarPaymentProvider
```

## App stores

An app store (Google Play, the App Store) sells inside the app, so it has no checkout page. Implement
`IPaymentStorePurchases`: the app sends the purchase it made (`StorePurchase`: the store's product id, the purchase token
or transaction id, and the account id the app passed to the store) to your server, which calls `ConfirmPurchaseAsync`
to check it with the store, acknowledge it where the store asks for that, and read the subscription; bind your
subscription to the result with `BindProvider` and apply it with `ProviderStateSync.Apply`. `RestorePurchasesAsync`
does the same for the purchases an app finds after a reinstall or on a new device, and returns the live subscriptions
only. A store that can also report ended subscriptions and one-off purchases implements `IPaymentStoreRestore`:
`RestoreAllAsync` returns a `StoreRestore` with every subscription (its status says whether it ended) and every one-off
purchase (`ProviderOneOffOrder`).

Polar and Stripe answer `GetProductAsync` as `IPaymentProducts` too, so code that only checks price links can ask for
that role (`registry.Resolve<IPaymentProducts>(name)`), and a store provider can answer it without a checkout.

Store notifications often carry only a token, and verifying them can need the signer's current keys: override
`VerifyWebhookAsync` and `MapEventAsync`, and implement `IPaymentEventConfirmation` when the store needs a purchase
acknowledged once its event is applied; the Hosting package calls `ConfirmAsync` after saving the changes and retries it
until it succeeds. Provider customer and subscription ids may be up to `Subscription.MaxProviderIdLength` (1,100)
characters, enough for a purchase token; `BindProvider` refuses a longer one.

## Rules every provider follows

- **Name**: 1 to 64 letters, digits, `-` or `_` (`PaymentProviders.IsValidName`), unique in the registry and stable
  forever, since subscriptions, prices, payments and webhook rows store it. Expose it as a constant.
- **No exceptions for the provider's answers.** Return `Result<T>` or `SubscriptionError`:
  `ProviderUnavailable` (down, throttled, timeout: a retry may work), `ProviderSetup` (bad credentials or scopes),
  `Conflict` (refused, with `FieldErrors`), `NotFound`, `NotSupported` (the provider has no way to do it). Set
  `ProviderStatusCode` to the HTTP status the provider refused with. Throw only for null arguments.
- **No retries of non-idempotent calls.** Retry a POST only when the provider supports idempotency keys. Checkout,
  one-off checkout, refund and plan-change requests carry an `IdempotencyKey`: send it when the provider takes one, and
  make one per call when it is null.
- **Bound every call** with a timeout, and take time from an injected `TimeProvider`.
- **Amounts** come back in minor units (`long`), as the provider reports them, with the currency.
- **Stamp your ids** (`SubscriberId`, `SubscriptionId`, `PriceId`, `PurchaseId`) into the provider's metadata on checkout,
  so events find their records without a lookup table.

## Ending a subscription

`IPaymentSubscriptionEnding` ends a subscription at once, where `IPaymentSubscriptionControl` cancels it at the period
end. Apps call it before deleting an account, so a success must be true:

- **Success** means no renewal is charged, no failed payment is retried, and the subscriber cannot switch the
  subscription back on. `AccessEndsAt` is when the provider itself ends access (UTC): now, or the end of the paid period.
- **Already ended** is a success too, with the date it ended, so a call that timed out can be repeated.
- **Cancelling at the period end** is not ended. End it, and never withdraw that cancellation on the way: if your code
  stopped in between, the subscriber would be charged again.
- **A subscription the provider cannot end** answers false from `CanEndAsync` and `NotSupported` from `EndAsync`.

## Mapping events

`VerifyWebhook` checks the signature over the raw body and returns a `PaymentWebhookEnvelope` (the provider's event id,
type and payload). `MapEvent` turns it into `PaymentEventFacts`:

| Kind | Fill |
| --- | --- |
| `Subscription` | `ProviderSubscriptionId`, `SubscriberId`, `Subscription` (`ProviderSubscriptionState`) |
| `OrderPaid` | `Order` (`ProviderOrder`), with `DiscountAmountMinor` and `IsProrated` when they apply |
| `OneOffOrderPaid` | `OneOffOrder` with the `PurchaseId` you stamped, the provider's discount in `DiscountAmountMinor`, and what it sold in `ProductId` and `Quantity` when the provider says |
| `Refund` | `Refund` (`ProviderRefundReport`) |
| `Dispute` | `Dispute` (`ProviderDisputeReport`) |
| `Ignored` | `PaymentEventFacts.Ignored` for anything the engine does not follow |

`ProviderSubscriptionState.ModifiedAt` orders reports, so an older one never overwrites a newer one. Use the
provider's own last-modified instant; a provider that keeps none (Stripe) reports the time it read the subscription,
which is safe because events are applied from a fresh read. Map statuses onto `ProviderStatus`, and set `Ended` when
the provider will never bill it again. `GetSubscriptionAsync` returns the same record read fresh, because the payload
of an old event may be stale.

Fill `ProductId` with the provider's price id that your prices list, `Quantity` with the seats billed, and
`PendingChange` with a change the provider holds, so plan and seat changes made at the provider reach your subscription.
`ModifiedAt` must move when only the pending change does, or the report reads as one already applied.

When an event names something `MapEvent` cannot turn into your records without a call (a refund that names the payment
but not the invoice it paid), implement `IPaymentEventResolver` too. The Hosting package calls `ResolveAsync` after
`MapEvent`, retrying while the provider is down.

## Turning orders into invoices

`ProviderPayments` keeps your invoices and payments in step with the provider, one invoice per paid order:

```csharp
var invoice = ProviderPayments.InvoiceOrder(order, subscription, plan, price);       // one line, discount shown
var payment = ProviderPayments.RecordOrder(order, invoice.Value!, provider, "card"); // marks the invoice paid
```

The line holds the units the order reports (`ProviderOrder.Quantity`: Polar's seats, Stripe's line quantity), the unit
amount before the discount, and the amount paid. With the subscription's price, a discount that is the price's
introductory discount at the provider (`Price.IntroProviderDiscountIds`) shows as an introductory period and is counted
as used. Without the price the line is named after the plan.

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
(`ProviderUnavailable`) and a 401 or 403 (`ProviderSetup`). For `EndAsync`, also cover one that has already ended, one set
to cancel at the period end, and a refusal while it is still running.

---

<!-- nav -->

- Previous: [Refunds and disputes](refunds-and-disputes.md)
- [Documentation home](../README.md)
- Next: [Dashboard](dashboard.md)
