# Troubleshooting

_Step 21 of 21 in the [reading order](README.md#reading-order)._

Common problems, what causes them and the fix. Each links to the page with the details.

## Setup and storage

| Symptom | Cause | Fix |
| --- | --- | --- |
| `No payment provider named '...' is registered.` | The subscription's provider name does not match a registered provider. Names are compared exactly, case included. | Bind subscriptions with the `PaymentProviders` constants, for example `PaymentProviders.Polar`, and register each provider once ([Writing a payment provider](flows/providers.md)). |
| `The ... payment provider does not do that.` | The provider does not implement the role you resolved, for example checkout on the Manual provider. | Check the role first, or handle the `Conflict` result ([Writing a payment provider](flows/providers.md)). |
| `Two payment providers are named '...'` when the app starts | The same provider is registered twice. | Register each provider once. |
| The migration has no billing tables | `ApplySubscriptionModel` is not called in `OnModelCreating`. | Call it, then add the migration again ([EF Core storage](flows/ef-core.md#setup)). |
| `DbUpdateConcurrencyException` on save | Two writers changed the same subscription. | Expected: reload the subscription and retry ([Concurrency](flows/ef-core.md#concurrency)). |
| Insert fails on Oracle with a NULL in `CreatedBy` | Oracle stores an empty string as NULL. | Fill `CreatedBy` in your audit interceptor ([EF Core storage](flows/ef-core.md)). |
| SQLite in-memory tables vanish between calls | Each new connection gets a new, empty in-memory database. | Open one `SqliteConnection` and keep it open for the app or test lifetime ([EF Core storage](flows/ef-core.md)). |
| No MySQL or Oracle provider for .NET 11 | Those providers have no EF Core 11 release yet. | Target .NET 10 for those databases. |

## Payments and webhooks

| Symptom | Cause | Fix |
| --- | --- | --- |
| Every webhook delivery is refused | The webhook secret is wrong, or the body was changed before verification. | Copy the secret from the provider's dashboard again, and verify the raw request body, read before any JSON parsing ([Polar](flows/polar.md)). |
| Webhooks fail right after a secret rotation | Deliveries signed with the old secret are still arriving. | Keep the old secret in `PreviousWebhookSecret` until they stop ([Polar](flows/polar.md)). |
| Stripe events map oddly or lose fields | The webhook endpoint runs on another API version than `StripeOptions.ApiVersion`. | Set the endpoint to the same version ([Stripe](flows/stripe.md)). |
| A Stripe portal link fails with `Validation` | Stripe opens the portal by customer, and no customer id was given. | Pass the subscription's `ProviderCustomerId` in `PaymentPortalRequest` ([Stripe](flows/stripe.md#portal-and-cancellation)). |
| A Stripe plan change is refused | The subscription has more than one item. | Change it in Stripe; only one-item subscriptions are changed by the package ([Stripe](flows/stripe.md#plan-and-seat-changes)). |
| Some deliveries are refused as replays | The server clock is off, or deliveries were retried late. | Sync the clock; widen `WebhookTolerance` only if you must ([Polar](flows/polar.md)). |
| The same event seems to arrive twice | Providers retry deliveries. | The inbox stores each provider event once and returns null for a repeat: skip it ([Webhooks](flows/webhooks.md)). |
| A result fails with `ProviderUnavailable` | The provider was down, throttled or timed out. | Try again later; when the error's `RetryAt` is set, not before then ([Polar](flows/polar.md)). |
| A result fails with `NotSupported` | The provider has no way to do this for that subscription. | Hide the action when `CanEndAsync` is false; a retry or a new key does not help ([Cancellation](flows/cancellation.md#end-now)). |
| Queries return nothing for another subscriber, or an admin screen sees one subscriber only | `SubscriberFilter` is set and scopes every query to the current subscriber. | For admin screens and jobs, call `IgnoreQueryFilters([SubscriptionModelBuilderExtensions.SubscriberFilterName])` ([EF Core storage](flows/ef-core.md#scoping-to-one-subscriber)). |
| A delivery shows as `Unmatched` (Hosting) | No subscription is bound to the provider's subscription, and none carries the id the checkout stamped. | Fix the binding or the checkout metadata, then `WebhookProcessor.ReplayAsync`; if you ended and deleted the subscription yourself, ignore it ([Running it in the background](flows/hosting.md#the-staff-list-and-replay)). |
| A refund or one-off order delivery is `Failed` with "No consumer is registered" (Hosting) | Hosting does not apply those kinds itself. | Register an `IProviderEventConsumer` for the kind with `AddEventConsumer`, then replay ([Running it in the background](flows/hosting.md#swap-the-parts)). |
| A new subscription's delivery is `Failed` with "is linked to no price" (Hosting) | No price lists the provider's product, so the plan it pays for is unknown. | Link the product with `Price.SetProviderPriceIds`, then replay ([Plans and prices](flows/plans-and-prices.md#linking-prices-to-a-provider)). |
| Deliveries stay `Pending` and nothing processes them (Hosting) | Neither the built-in worker nor your own dispatcher is running. | Call `AddWorker()`, or `UseDispatcher<T>()` with a handler that calls `ProcessAsync` ([Running it in the background](flows/hosting.md#run-it-from-your-own-queue)). |
| A result fails with `ProviderSetup` | The access token or secret key is missing, wrong or lacks a scope or permission. | Fix the key in configuration ([Polar](flows/polar.md), [Stripe](flows/stripe.md)). |

## Renewals and access

| Symptom | Cause | Fix |
| --- | --- | --- |
| Renewals and reminders never happen | The sweep job is not running. | Schedule it every few minutes ([Renewals and the sweep](flows/renewals-and-sweep.md)), or use Hosting's worker ([Running it in the background](flows/hosting.md)). |
| Two invoices fail to save with the same number | Two saves drew the same number from `invoice_sequences`. | Expected under contention: run the unit of work again ([EF Core storage](flows/ef-core.md#invoice-numbers)). |
| A subscription stays claimed after a worker crashed | Its sweep lease has not expired yet. | Wait for the lease to run out; it is picked up again then ([Renewals and the sweep](flows/renewals-and-sweep.md)). |
| A subscriber keeps access after cancelling | Cancelling ends the subscription at the end of the paid period, not at once. | Expected. To end it now, see [Cancellation](flows/cancellation.md). |
| A paid subscription is locked | It went overdue and the grace period ran out. | Record a payment: `SubscriptionLifecycle.Pay` unlocks it and starts a new cycle ([Cancellation](flows/cancellation.md), [Manual billing](flows/manual-billing.md)). |

Still stuck? Open an issue at <https://github.com/masonlab-one/subscriptions/issues>.

---

<!-- nav -->

- Previous: [Dashboard](flows/dashboard.md)
- [Documentation home](README.md)
