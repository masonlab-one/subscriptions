# Polar

_Step 6 of 21 in the [reading order](../README.md#reading-order)._

`MasonLab.Subscriptions.Polar` connects the engine to [Polar](https://polar.sh), a merchant of record: Polar takes the
payment, handles sales tax and VAT, and reports back by webhook. Its provider roles include
checkout, event receiver, subscription control (portal and cancellation), ending a subscription, plan changes and refunds.

## Setup

```csharp
services.AddOptions<PolarOptions>().BindConfiguration("Polar");
services.AddPolarPayments();
services.AddSingleton(sp => new PaymentProviderRegistry(sp.GetServices<IPaymentProvider>()));
```

```json
{
  "Polar": {
    "Sandbox": true,
    "AccessToken": "from your secret store",
    "WebhookSecret": "from your secret store"
  }
}
```

| Option | Default | Meaning |
| --- | --- | --- |
| `AccessToken` | none | Organization access token (`polar_oat_…`). Scopes: checkouts, customers, customer sessions, subscriptions, products, refunds. |
| `Sandbox` | `false` | Use `sandbox-api.polar.sh` with test cards. |
| `BaseAddress` | none | Override the API address (a proxy, or a fake server in tests). |
| `ApiVersion` | `2026-10` | Sent as `Polar-Version`. Move it only after checking Polar's changelog. |
| `WebhookSecret` | none | The endpoint's signing secret (`whsec_…`). Without it every delivery is refused. |
| `WebhookSecretCreatedAt` | none | When the secret was created; older secrets are signed with Polar's earlier scheme. |
| `PreviousWebhookSecret` | none | Still accepted during a rotation, until you clear it. |
| `WebhookTolerance` | 5 minutes | How old a delivery may be before it is refused as a replay. |
| `CallTimeout` | 10 seconds | Bound on every API call. |
| `BusinessCustomers` | `false` | Checkouts ask for a company name and tax id. |
| `CheckMultipleSubscriptions` | `false` | Before a checkout for a subscriber who already holds a trialing, active or past-due Polar subscription, read whether the organization allows several per customer, and refuse with `ProviderSetup` if not. Needs the `organizations:read` scope. |

`AddPolarPayments` (in `PolarServiceCollectionExtensions`) registers the provider as `IPaymentProvider` and returns its
`IHttpClientBuilder`. The provider registers under `PolarOptions.ProviderName`. Use that name (or the provider's `Name`)
as the key in
`Price.SetProviderPriceIds` and when you bind subscriptions.

## In Polar's dashboard

1. Create a product per plan and interval. Copy each product's id into the matching price:
   `price.SetProviderPriceIds(new Dictionary<string, string> { [PolarOptions.ProviderName] = "prod_…" })`.
2. Check the link with `GetProductAsync("prod_…")`: name, recurring or not, interval, amounts per currency, archived.
3. Add a webhook endpoint pointing at your app, with at least `subscription.*`, `order.paid`, `refund.created` and
   `refund.updated`, and put its secret in `WebhookSecret`.
4. For an intro price, create a Polar discount and link it with `price.SetIntro(..., providerDiscountIds)`.

## How records are matched

Every checkout stamps metadata that Polar copies onto the subscription and its orders:

| Key | Value |
| --- | --- |
| `subscriber_id` | your subscriber id |
| `price_id` | your price id |
| `subscription_id` | your subscription id (subscription checkouts) |
| `purchase_id` | your purchase id (one-off checkouts) |

The subscriber id is also the Polar customer's external id, so one subscriber is one Polar customer and every event
finds its records without a lookup table.

## Events

| Polar event | Maps to |
| --- | --- |
| `subscription.*` | `Subscription`, with the subscription's state. Apply the state read back with `GetSubscriptionAsync`. |
| `order.paid` (subscription) | `OrderPaid`, with the net amount, discount, proration flag and period |
| `order.paid` (no subscription) | `OneOffOrderPaid`, with your purchase id |
| `refund.created`, `refund.updated` | `Refund`, or `Dispute` when the refund carries a dispute that was not prevented |
| anything else | `Ignored` |

Polar statuses map to `ProviderStatus` (`trialing`, `active`, `past_due`, `canceled`, `unpaid`, `paused`); a subscription
with `ended_at` set, or `incomplete_expired`, is reported as ended.

Webhooks are verified with Standard Webhooks: HMAC-SHA256 over `webhook-id`, `webhook-timestamp` and the body,
compared in constant time, with the timestamp inside `WebhookTolerance`.

## Finding a subscriber's subscriptions

`ListCustomerSubscriptionsAsync(subscriberId)` (`IPaymentCustomerSubscriptions`) lists every Polar subscription of the
customer whose external id is the subscriber id, ended ones included. Hosting's reconciliation uses it to find a first
payment whose webhooks were all lost.

## Portal and cancellation

```csharp
var control = registry.Resolve<IPaymentSubscriptionControl>(subscription).Value!;
var portal = await control.GetPortalLinkAsync(new PaymentPortalRequest(subscription.SubscriberId, returnUrl), ct);
await control.SetCancelAtPeriodEndAsync(subscription.ProviderSubscriptionId!, cancel: true, ct);
```

The portal is Polar's customer portal for the subscriber (cards, invoices, cancel). Changes made there come back as
`subscription.updated` events.

## Ending a subscription

```csharp
var ending = registry.Resolve<IPaymentSubscriptionEnding>(subscription).Value!;
var ended = await ending.EndAsync(subscription.ProviderSubscriptionId!, ct); // ended.Value!.AccessEndsAt
```

`EndAsync` revokes the subscription at once, also when it is past due or already set to cancel at the period end, and
Polar cannot undo it. It needs only the `subscriptions:write` scope. See [End now](cancellation.md#end-now) for the order
to do things in when you delete an account.

- Polar answers 403 both for a token without the scope and for a subscription that has already ended, so after a refusal
  the provider reads the subscription: ended is a success with the date, still running is the error.
- A cancellation set for the period end is never withdrawn, whatever Polar answers.
- On an active subscription with a usage-based price, Polar bills the usage so far when it ends.
- `CanEndAsync` is always true and calls nobody: Polar can end every subscription it sells.

## Discounts

A checkout sends `ProviderDiscountId` as `discount_id`. On a running subscription, `SetSubscriptionDiscountAsync`
(`IPaymentSubscriptionDiscounts`) sets a Polar discount, or removes it with `null`; Polar bills it from the next cycle.
The discount in force is read into `ProviderSubscriptionState.ProviderDiscountId`, and each paid order carries
`ProviderOrder.ProviderDiscountId` beside `DiscountAmountMinor`.

## A second subscription per customer

Polar lets a customer hold one subscription unless the organization turns on "Allow multiple subscriptions". With
`CheckMultipleSubscriptions`, a subscription checkout for a subscriber who already holds a trialing, active or past-due
one (the subscriptions Polar itself counts) first reads that setting, and answers `ProviderSetup` when it is off, so it
is not mistaken for a refused field: change the existing subscription's plan, or turn the setting on. Subscribers
whose subscriptions are all ended, paused, unpaid or incomplete check out without the extra read.

## Plan and seat changes

`PolarPaymentProvider` implements `IPaymentPlanChange` (see [Plan changes](plan-changes.md#changes-billed-by-a-provider)).
`ChargeNow` is Polar's `invoice`, `NextInvoice` its `prorate` and `NextPeriod` its `next_period`. Polar changes the
product and the seats in separate calls, so a change of both is two calls, the product first; if the second is refused
the first stands, and your subscription follows Polar's next report. A declined charge comes back as a `Conflict` with
nothing changed, and so does a change while Polar holds another (withdraw it with `CancelPendingChangeAsync`). Seats are
read from the subscription's `seats` and a held change from its `pending_update`; checkouts send `Quantity` as `seats`,
and `MinQuantity` and `MaxQuantity` as `min_seats` and `max_seats`, which let the buyer pick the seats on Polar's
checkout page (seat-based products only).
Polar does not move a subscription's `modified_at` when it adds or changes a `pending_update`, so a report is ordered
by the latest of `modified_at` and the pending update's `created_at` and `modified_at`.

`GetProductAsync` reads a seat-based price's bands into `ProviderProductPrice.SeatTiers` (with `GraduatedSeatTiers`);
a price with one band also reads as `AmountMinor`, the amount per seat, to compare with a per-unit price of yours.

## Lower-level helpers

The provider uses these itself; they are public for tests, a custom webhook endpoint or a worker that only maps events.

| Class | What it does |
| --- | --- |
| `PolarWebhookVerifier` | `Verify(keys, tolerance, headers, body, now)` checks the `webhook-id`, `webhook-timestamp` and `webhook-signature` headers (Standard Webhooks) against the raw body; `KeyFor(secret, createdAt)` and `KeysForPrevious(secret)` build the keys; `Sign(key, id, timestamp, body)` returns the headers that sign a body, for your tests. The check runs on the Standard Webhooks scheme of [MasonLab.Webhooks.Signatures](https://www.nuget.org/packages/MasonLab.Webhooks.Signatures) |
| `PolarEventMapper` | `TypeOf(payload)` reads the event type; `Map(type, payload)` turns it into `PaymentEventFacts`; `RefundStatusOf(status)` maps a refund status |
| `PolarSubscriptionMapper` | `Map(json)` turns a Polar subscription into `ProviderSubscriptionState`; `StatusOf(status)` maps its status |
| `PolarProductMapper` | `Map(json)` turns a Polar product into `ProviderProduct` |
| `PolarMetadata` | The metadata keys a checkout stamps: `subscriber_id`, `price_id`, `subscription_id`, `purchase_id` |

A test that posts a signed delivery to your endpoint:

```csharp
var key = PolarWebhookVerifier.KeyFor(options.WebhookSecret!, createdAt: null);
foreach (var (name, value) in PolarWebhookVerifier.Sign(key, "msg_1", time.GetUtcNow(), body))
{
    request.Headers.Add(name, value);
}
```

## Errors and retries

Every call returns a result, never throws for Polar's answers:

| Code | Meaning |
| --- | --- |
| `ProviderUnavailable` | Polar was down, throttled or timed out, or the resilience pipeline refused the call (a timeout, an open circuit). Try again later, after `RetryAt` when it is set. |
| `ProviderSetup` | The token is missing, wrong or lacks a scope. Tell an operator. |
| `Conflict` | Polar refused the request; `FieldErrors` names the fields. A declined plan-change payment too. |
| `NotFound` | The product, subscription or order does not exist. |

`ProviderStatusCode` holds the HTTP status Polar refused with, for your logs. It is null when Polar gave no answer.

`AddPolarPayments` adds Polar's own resilience pipeline (`PolarResilience`) and removes any default one your app adds
to every client:

- A read (GET) that fails with a 5xx, a 408 or a dropped connection is retried once, after half a second.
- POSTs and PATCHes (checkouts, customer sessions, refunds, cancellation, plan changes) are never retried, because
  Polar has no idempotency key and a retried refund could pay twice. Requests' `IdempotencyKey` is not sent.
- Each attempt may take 4 seconds and the whole call 9, inside `PolarOptions.CallTimeout`.
- A 429 is answered at once and does not count toward opening the circuit breaker. The error's `RetryAt` says when
  Polar asked to be called again (its `Retry-After`, kept between 1 second and 15 minutes; 60 seconds when it names
  none). Work that can wait, such as a reconciliation, should hold off until then.

If you build your own client, `UsePolarResilience()` adds the same pipeline to any `IHttpClientBuilder`.
`ProviderRetryAfter.Until(header, now)` reads a `Retry-After` value the same way for any provider.

---

<!-- nav -->

- Previous: [Base entity types](shared-kernel.md)
- [Documentation home](../README.md)
- Next: [Stripe](stripe.md)
