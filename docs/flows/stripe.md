# Stripe

_Step 7 of 20 in the [reading order](../README.md#reading-order)._

`MasonLab.Subscriptions.Stripe` connects the engine to [Stripe](https://stripe.com). Stripe takes the payment and
reports back by webhook. It is not a merchant of record: registering for sales tax or VAT and filing returns stay
yours, with Stripe Tax as an option. It implements every provider role: checkout, event receiver and resolver,
subscription control (portal and cancellation), plan and seat changes, and refunds.

## Setup

```csharp
services.AddOptions<StripeOptions>().BindConfiguration("Stripe");
services.AddStripePayments();
services.AddSingleton(sp => new PaymentProviderRegistry(sp.GetServices<IPaymentProvider>()));
```

```json
{
  "Stripe": {
    "SecretKey": "from your secret store",
    "WebhookSecret": "from your secret store"
  }
}
```

| Option | Default | Meaning |
| --- | --- | --- |
| `SecretKey` | none | Secret or restricted key (`sk_…`, `rk_…`). A test-mode key works against test mode. |
| `BaseAddress` | none | Override the API address (a proxy, or a fake server in tests). |
| `ApiVersion` | `2026-12-16.endive` | Sent as `Stripe-Version`. Set your webhook endpoint to the same version. |
| `WebhookSecret` | none | The endpoint's signing secret (`whsec_…`). Without it every delivery is refused. |
| `PreviousWebhookSecret` | none | Still accepted while you roll the secret, until you clear it. |
| `WebhookTolerance` | 5 minutes | How old a delivery may be before it is refused as a replay. |
| `CallTimeout` | 15 seconds | Bound on every API call, retries included. |
| `AutomaticTax` | `false` | Checkouts turn on Stripe Tax. Set Stripe Tax up in your dashboard first. |
| `BusinessCustomers` | `false` | Checkouts collect the buyer's tax id. |

A restricted key needs write access to Checkout Sessions, Customer portal, Subscriptions, Subscription schedules,
Invoices and Refunds, and read access to Prices and Products, as you use them.

Polar and Stripe can be registered side by side: each registers under its own name (`StripeOptions.ProviderName`),
which is the key in `Price.SetProviderPriceIds` and the provider a subscription is bound to.

## In Stripe's dashboard

1. Create a product per plan, and a recurring price per interval. Copy each price's id into the matching price:
   `price.SetProviderPriceIds(new Dictionary<string, string> { [StripeOptions.ProviderName] = "price_…" })`. For a
   per-unit (seat) price, use a Stripe price billed per unit.
2. Check the link with `GetProductAsync("price_…")`: name, recurring or not, interval, amounts per currency (its
   currency options), archived.
3. Add a webhook endpoint pointing at your app on the same API version as `ApiVersion`, with the events below, and put
   its secret in `WebhookSecret`.
4. Turn on the customer portal, and choose there what subscribers may change themselves (plans, seats, cancellation).
   Changes made there reach your subscriptions through the same events.
5. For an intro price, create a coupon (or a promotion code, `promo_…`) and link it with
   `price.SetIntro(..., providerDiscountIds)`.

## How records are matched

Every checkout stamps metadata on the Checkout Session and on the subscription (or, for a one-off, the payment) it
creates:

| Key | Value |
| --- | --- |
| `subscriber_id` | your subscriber id (also the session's `client_reference_id`) |
| `price_id` | your price id |
| `subscription_id` | your subscription id (subscription checkouts) |
| `purchase_id` | your purchase id (one-off checkouts) |

Stripe creates the customer at checkout. The subscription event binds it (`ProviderCustomerId`), which opens the
portal later.

## Events

| Stripe event | Maps to |
| --- | --- |
| `customer.subscription.created`, `.updated`, `.deleted`, `.paused`, `.resumed`, `.pending_update_applied`, `.pending_update_expired` | `Subscription`, with the subscription's state. Apply the state read back with `GetSubscriptionAsync`. |
| `invoice.paid` (raised by a subscription) | `OrderPaid`: the invoice id is the order id, with the amount paid, discount, proration flag and the period of its renewal line |
| `checkout.session.completed`, `.async_payment_succeeded` (one-off, paid) | `OneOffOrderPaid`, with your purchase id; the PaymentIntent is the order id |
| `refund.created`, `.updated`, `.failed` | `Refund` |
| `charge.dispute.created`, `.updated`, `.closed` | `Dispute`: `lost` is lost, `won` and `warning_closed` are won, the rest open |
| anything else | `Ignored` |

A refund or dispute names the payment, not the invoice. `ResolveAsync` (`IPaymentEventResolver`) looks up the invoice
the payment paid, so the report names the order your payment was recorded under. The Hosting package calls it for you;
without Hosting, call it after `MapEvent`.

A subscription is read as its first item: the item's price is `ProductId` and its quantity is `Quantity`. Stripe
statuses map to `ProviderStatus` (`trialing`, `active`, `past_due`, `canceled`, `unpaid`, `paused`); `canceled` and
`incomplete_expired` are reported as ended, and a `cancel_at` date counts as cancelling. Stripe keeps no last-changed
time, so `ModifiedAt` is when the subscription was read: events are applied from a fresh read, which keeps them in
order.

Webhooks are verified with Stripe's scheme: HMAC-SHA256 over `"{t}.{body}"` with the signing secret, every `v1`
signature compared in constant time, with `t` inside `WebhookTolerance`.

## Finding a subscriber's subscriptions

`ListCustomerSubscriptionsAsync(subscriberId)` (`IPaymentCustomerSubscriptions`) searches Stripe's subscriptions by the
`subscriber_id` metadata every checkout stamps. Stripe's search can lag a new subscription by about a minute, which
suits Hosting's daily reconciliation, the place it is used, to find a first payment whose webhooks were all lost.

## Portal and cancellation

```csharp
var control = registry.Resolve<IPaymentSubscriptionControl>(subscription).Value!;
var request = new PaymentPortalRequest(subscription.SubscriberId, returnUrl)
{
    ProviderCustomerId = subscription.ProviderCustomerId,
};
var portal = await control.GetPortalLinkAsync(request, ct);
await control.SetCancelAtPeriodEndAsync(subscription.ProviderSubscriptionId!, cancel: true, ct);
```

Stripe opens the portal by customer, so `ProviderCustomerId` is required.

## Quantity on the checkout page

A checkout sends `Quantity` as the line item's quantity. `MinQuantity` and `MaxQuantity` turn on Stripe's adjustable
quantity, so the buyer can change it on the checkout page within those bounds (from 1 when only a maximum is set, to 99
when only a minimum is).

## Plan and seat changes

`StripePaymentProvider` implements `IPaymentPlanChange` (see
[Plan changes](plan-changes.md#changes-billed-by-a-provider)) on subscriptions with one item:

| `ProviderProration` | At Stripe |
| --- | --- |
| `ChargeNow` | `proration_behavior=always_invoice` with `payment_behavior=pending_if_incomplete`: the change waits for the invoice to be paid. A declined card or a bank asking the subscriber to confirm comes back as `AwaitingPayment`, with the invoice's payment page as `PaymentUrl` and when it lapses as `EffectiveAt`. |
| `NextInvoice` | `proration_behavior=create_prorations`: applied now, the difference on the next invoice |
| `NextPeriod` | A subscription schedule: this period as it is, then the new price from the period end, then released. Comes back as `Scheduled`. |

`CancelPendingChangeAsync` voids the invoice a held change waits on and releases the schedule. A change held for
payment is reported in `ProviderSubscriptionState.PendingChange`; a scheduled one is not.

## Refunds

```csharp
var refunds = registry.Resolve<IPaymentRefunds>(subscription).Value!;
var request = new ProviderRefundRequest(payment.Reference, amount, payment.Currency, "Duplicate charge")
{
    IdempotencyKey = $"refund-{requestId}",
};
var refund = await refunds.RefundAsync(request, ct);
```

The payment reference is the order id it was recorded under: a subscription invoice (`in_…`), whose payment is looked
up first, or a one-off PaymentIntent (`pi_…`). An invoice with no payment to refund is `NotFound`.

## Lower-level helpers

| Class | What it does |
| --- | --- |
| `StripeWebhookVerifier` | `Verify(secrets, tolerance, headers, body, now)` checks the `Stripe-Signature` header against the raw body; `Sign(secret, timestamp, body)` returns the `Stripe-Signature` header for a body, for your tests. The check runs on the Stripe scheme of [MasonLab.Webhooks.Signatures](https://www.nuget.org/packages/MasonLab.Webhooks.Signatures) |
| `StripeEventMapper` | `TypeOf(payload)` reads the event type; `Map(type, payload)` turns it into `PaymentEventFacts`; `RefundStatusOf(status)` maps a refund status |
| `StripeSubscriptionMapper` | `Map(json, observedAt)` turns a Stripe subscription into `ProviderSubscriptionState`; `StatusOf(status)` maps its status |
| `StripeProductMapper` | `Map(json)` turns a Stripe price, with its product, into `ProviderProduct` |
| `StripeMetadata` | The metadata keys a checkout stamps |

## Errors and retries

Every call returns a result, never throws for Stripe's answers:

| Code | Meaning |
| --- | --- |
| `ProviderUnavailable` | Stripe was down, throttled or timed out, or the resilience pipeline refused the call (a timeout, an open circuit). Try again later, after `RetryAt` when it is set. |
| `ProviderSetup` | The key is missing or wrong (401), or a restricted key lacks a permission (403). Tell an operator. |
| `Conflict` | Stripe refused the request; `FieldErrors` names the field with Stripe's error code, never the value. A declined payment too. |
| `NotFound` | The price, subscription, invoice or payment does not exist. |

`AddStripePayments` adds Stripe's resilience pipeline (`StripeResilience`) and removes any default one your app adds
to every client. Every POST carries an `Idempotency-Key`: the request's `IdempotencyKey` when you set one (use your own
request's id, so a retry from your queue is safe too), or one made per call. So any call that fails with a 5xx, a 408
or a dropped connection is retried twice, and Stripe runs it once. A 429 is answered at once with `RetryAt`.
`UseStripeResilience()` adds the same pipeline to any `IHttpClientBuilder`.

## Not included

Metered (usage-based) prices, subscriptions with several items, Stripe Connect, and quotes and invoices you create in
Stripe yourself are not handled by this package.

---

<!-- nav -->

- Previous: [Polar](polar.md)
- [Documentation home](../README.md)
- Next: [Plans and prices](plans-and-prices.md)
