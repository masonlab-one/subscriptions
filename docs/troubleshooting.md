# Troubleshooting

_Step 18 of 18 in the [reading order](README.md#reading-order)._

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
| Every webhook delivery is refused | The webhook secret is wrong, or the body was changed before verification. | Copy the secret from the Polar dashboard again, and verify the raw request body, read before any JSON parsing ([Polar](flows/polar.md)). |
| Webhooks fail right after a secret rotation | Deliveries signed with the old secret are still arriving. | Keep the old secret in `PreviousWebhookSecret` until they stop ([Polar](flows/polar.md)). |
| Some deliveries are refused as replays | The server clock is off, or deliveries were retried late. | Sync the clock; widen `WebhookTolerance` only if you must ([Polar](flows/polar.md)). |
| The same event seems to arrive twice | Providers retry deliveries. | The inbox stores each provider event once and returns null for a repeat: skip it ([Webhooks](flows/webhooks.md)). |
| A result fails with `ProviderUnavailable` | The provider was down, throttled or timed out. | Try again later; when the error's `RetryAt` is set, not before then ([Polar](flows/polar.md)). |
| Queries return nothing for another subscriber, or an admin screen sees one subscriber only | `SubscriberFilter` is set and scopes every query to the current subscriber. | For admin screens and jobs, call `IgnoreQueryFilters([SubscriptionModelBuilderExtensions.SubscriberFilterName])` ([EF Core storage](flows/ef-core.md#scoping-to-one-subscriber)). |
| A result fails with `ProviderSetup` | The access token is missing, wrong or lacks a scope. | Fix the token in configuration ([Polar](flows/polar.md)). |

## Renewals and access

| Symptom | Cause | Fix |
| --- | --- | --- |
| Renewals and reminders never happen | The sweep job is not running. | Schedule it every few minutes ([Renewals and the sweep](flows/renewals-and-sweep.md)). |
| A subscription stays claimed after a worker crashed | Its sweep lease has not expired yet. | Wait for the lease to run out; it is picked up again then ([Renewals and the sweep](flows/renewals-and-sweep.md)). |
| A subscriber keeps access after cancelling | Cancelling ends the subscription at the end of the paid period, not at once. | Expected. To end it now, see [Cancellation](flows/cancellation.md). |
| A paid subscription is locked | It went overdue and the grace period ran out. | Record a payment: `SubscriptionLifecycle.Pay` unlocks it and starts a new cycle ([Cancellation](flows/cancellation.md), [Manual billing](flows/manual-billing.md)). |

Still stuck? Open an issue at <https://github.com/masonlab-one/subscriptions/issues>.

---

<!-- nav -->

- Previous: [Writing a payment provider](flows/providers.md)
- [Documentation home](README.md)
