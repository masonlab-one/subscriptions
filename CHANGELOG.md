# Changelog

All notable changes to this project are recorded here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html). From 1.0.0 on, a breaking change to the public API (tracked
in `PublicAPI.*.txt`) needs a new major version.

## [Unreleased]

## [0.9.0] - 2027-01-01

### Before you upgrade
- **Coming from 0.8:** nothing to do. There is no database migration, and no public API was removed or changed.
- **Coming from 0.7 or earlier:** read the notes of every version you skip; some need a migration. In
  [0.8.0](https://github.com/masonlab-one/subscriptions/releases/tag/v0.8.0), link every product you sell to a price
  before you upgrade if you use `MasonLab.Subscriptions.Hosting` with an online provider. Otherwise a customer who buys
  an unlinked product pays, but is not activated until you link it and replay the failed deliveries.

### Added
- `IPaymentSubscriptionEnding`, a new provider role: `EndAsync` ends a running subscription at the provider at once, for
  example before you delete an account, and `CanEndAsync` says whether it can be. One that has already ended is a success
  with the date it ended (`ProviderSubscriptionEnd.AccessEndsAt`). Polar implements it.
- `SubscriptionErrorCodes.NotSupported`: the provider has no way to do what was asked.
- `SubscriptionError.ProviderStatusCode`: the HTTP status the provider refused with. Polar fills it on every call.

### Fixed
- Polar: a 408 is now `ProviderUnavailable`, so it can be retried, instead of `Validation`.

## [0.8.0] - 2027-01-01

### Before you upgrade
- **Link every product you sell to a price first** if you use `MasonLab.Subscriptions.Hosting` with an online
  provider. From this version, a new subscription whose provider product (Polar) or price (Stripe) is linked to no
  price of yours is not activated: its deliveries are recorded as `Failed`, so a customer who has paid waits until you
  link the product and replay them. Deliveries that fail this way are not retried on their own.
  1. Before upgrading, link each price you sell with `Price.SetProviderPriceIds` and save it.
     [Link your products before 0.8](https://github.com/masonlab-one/subscriptions/blob/main/docs/flows/hosting.md#link-your-products-before-08)
     has a check that lists the prices without a link.
  2. After upgrading, watch the `Failed` list. For a delivery that says "is linked to no price", link the product it
     names, then replay every failed delivery of that subscription with `WebhookProcessor.ReplayAsync`.

  Active subscriptions that already follow their provider keep renewing, linked or not. Apps that apply provider events
  with their own code see no change until they call `ProviderPlanSync.CheckFirstReport`.
- Coming from 0.7, there is no database migration, and no public API was removed or changed.

### Added
- `MasonLab.Subscriptions.Dashboard`, a new package: a read-only dashboard served by the app's own endpoints
  (`AddSubscriptionsDashboard`, `MapSubscriptionsDashboard`). Pages: overview, subscribers and one subscriber,
  invoices, payments, providers, webhooks and one webhook, in light and dark, with a menu that shrinks to its icons.
  `ReadFrom<TContext>()` reads the subscription tables; `ISubscriberNames` shows and searches the app's own names. It
  answers nobody outside Development until the endpoints require authorization (`DashboardAccess`), and logs a warning
  when that authorization names no policy or role. Its reads answer 401 or 403 instead of redirecting, and the
  dashboard then asks the reader to sign in again (`SignInPath`) or says they have no access. `CacheCounts()` keeps the
  overview's numbers and the tab counts in `HybridCache` (and Redis, when the app has it) for a minute; Refresh reads
  them again. `DashboardPage` adds pages from other packages as custom elements. A sample host shows it with made-up
  data, also as an API-only app with a dashboard sign-in of its own.
- `ProviderOneOffOrder.ProductId` and `Quantity`: what a one-off order sold, or null when the provider does not say.
  Polar fills both (`product_id`, `seats`).
- `ProviderPlanSync.CheckFirstReport`: checks that a new provider subscription's product is linked to one of your prices.

### Changed
- Hosting: a new subscription whose provider product is linked to no price is reported as failed instead of activated,
  and the failure names the product; see "Before you upgrade" above. Reconciliation reports such a subscription as
  drift and logs a warning.

## [0.7.0] - 2026-12-31

### Added
- `BillingCycle.QuoteRenewal`: what the next renewal bills, with the introductory amount and the scheduled units.
- `InvoiceTexts`, on `FirstPeriodOptions`, `RenewalOptions`, `UpgradeInvoiceOptions` and `AddedUnitsOptions`: invoice
  line texts in the app's own words. `ManualBilling.InvoiceFirstPeriod` overload with `FirstPeriodOptions`.
- `ProviderOneOffOrder.DiscountAmountMinor`, filled by Polar (`discount_amount`) and Stripe (`total_details`).
- `IPaymentProducts`: reading a provider's products as a role of its own; Polar and Stripe implement it.
- `IPaymentStoreRestore` and `StoreRestore`: restoring every store purchase, ended subscriptions and one-off purchases
  included.
- `RenewalOptions.ExtraLines`: add-on, coupon and other lines on a renewal, counted in the total that decides whether
  a `WhenPaid` renewal waits for payment. `InvoiceLineKind.Discount` for a reduction you add.
- `UpgradeInvoiceOptions.AddedUnitsInvoices`: with `PaidForCurrentPeriod`, paid invoices for added units add their
  unused time to the upgrade credit.
- `ProviderOrder.Quantity`, filled by Polar (the subscription's seats) and Stripe (the renewal line's quantity), and a
  `ProviderPayments.InvoiceOrder` overload that takes the subscription's price: the line keeps the units and shows an
  introductory discount as an introductory period. Hosting passes the price.
- `ManualBilling.InvoiceUpgrade` accepts a subscription in Grace: no credit, the new plan's full period.

### Changed
- Polar: the log line for a refused request (422) names each refused field and Polar's reason.
- An invoice line's `UnitAmount` is before its discount, so `Amount` is `Quantity` x `UnitAmount` less
  `DiscountAmount` (an introductory price or a provider's discount used to lower the unit amount).
- `ProviderPlanSync` holds the quantity the provider reports even beyond the price's fewest or most units, instead of
  fitting it.

### Fixed
- A scheduled move to a plan never held, with an introductory price, billed its first renewal in full and started the
  introductory periods one period late (`ManualBilling.Renew`, `BillingCycle.QuoteRenewal`).
- With `PaidForCurrentPeriod`, the upgrade credit left out units added during the period.

## [0.6.0] - 2026-12-28

### Fixed
- Manual billing with an introductory price on a per-unit price billed only the introductory amount, whatever the
  number of units. The introductory amount now takes the place of the base amount, and units beyond the included ones
  bill in full. Invoice totals for such subscriptions change.
- An immediate upgrade to a plan with an introductory price billed the full price, and the introductory periods only
  began at the next renewal. The upgrade invoice now bills the first introductory period.
- EF Core on MySQL: a save that failed its concurrency check could keep the rows written before the check in the same
  save, since the provider sends one batch without a transaction. `UseSubscriptions()` now makes every save on MySQL
  run in a transaction.
- Introductory periods left were not billed after the subscription moved to a new price of the same plan, interval and
  currency. They now follow such a price (`Subscription.IntroAppliesTo`).

### Added
- `ManualBilling.InvoiceAddedUnits`, `RecordAddedUnitsPayment` and `CompleteAddedUnits`: more units mid-period, billed
  for the time left, with the billing cycle unchanged (`AddedUnitsOptions`, units held at issue or on payment).
- `ManualBilling.InvoiceUpgrade` overload with `UpgradeInvoiceOptions`, including `UnusedTimeCredit` worked out by the
  caller; credit beyond the invoice comes back as `ExcessCredit`.
- `ManualBilling.Renew` overload with `RenewalOptions`: `RenewalMode.WhenPaid` starts the next period on payment (the
  subscription goes past due meanwhile; a zero total renews at once), and `RenewalDueFrom.PeriodStart` counts the due
  days from the period's start.
- `Subscription.IntroInterval`, `IntroCurrency`, `IntroAppliesTo` and `IntroAmountFor`.
- EF Core: invoices carry the portable `Revision`, so two payments cannot both settle one open invoice.

### Changed
- `Payment.Record` accepts zero for a provider's order that a discount covered in full, so `ProviderPayments.RecordOrder`
  keeps its order id. A payment by hand is still never zero.
- EF Core: coming from 0.5, add a migration (invoice `Revision`; subscription `IntroInterval`, `IntroCurrency`).

## [0.5.0] - 2026-12-27

### Changed
- `Subscription.MaxProviderIdLength` is 1,100 (was 1,024), so a Google Play purchase token with the app's package
  name in front fits. EF Core: the provider customer and subscription id columns widen to match, which needs a
  migration; the hashed `ProviderKey` and its unique index are unchanged.

## [0.4.0] - 2026-12-26

### Added
- `IPaymentSubscriptionDiscounts.SetSubscriptionDiscountAsync`: set or remove the provider's discount on a running
  subscription. Polar implements it.
- `ProviderSubscriptionState.ProviderDiscountId` and `ProviderOrder.ProviderDiscountId`; Polar reads both.
- `PaymentCheckoutRequest.MinQuantity` and `MaxQuantity`, so the buyer can choose the seats on the checkout page: Polar
  sends `min_seats` and `max_seats`, Stripe an adjustable quantity.
- `PolarOptions.CheckMultipleSubscriptions`: before a second subscription checkout, read whether the Polar organization
  allows several subscriptions per customer, and refuse with `ProviderSetup` if not. Only trialing, active and past-due
  subscriptions count, as at Polar. Off by default.

### Changed
- Polar refuses a checkout for fewer than one seat itself, instead of sending it.

## [0.3.0] - 2026-12-26

### Added
- New package `MasonLab.Subscriptions.Hosting`: the background work on the EF Core tables. `WebhookReceiver`
  verifies, stores once and dispatches; `WebhookProcessor` claims a delivery with a lease, reads the subscription back
  from the provider, applies it and records the outcome (`Applied`, `Ignored`, `Unmatched`, `Failed`), retrying
  failures that may pass after 1, 5 and 30 seconds (or a provider's `Retry-After`); staff list unmatched and failed
  deliveries and replay them. `ISubscriptionSweepRunner` sweeps (manual renewals with numbered invoices, reminders
  through `ISubscriptionNotifier`); `IProviderReconcileRunner` requeues lost deliveries, reconciles every bound
  subscription without taking access away, and runs `IReconcileStep`s. `ProviderHealth` holds off a provider that is
  down. Every step is a unit of work safe to run twice: run them from the optional built-in worker (`AddWorker`) or
  your own queue (`UseDispatcher`), and swap the inbox, applier, notifier or add event consumers.
- `LostDisputePolicy` (`Flag`, `Lock`, `End`), `PaymentStatus.DisputeLost`, `Payment.MarkDisputeLost` with the
  `PaymentDisputeLost` event, and `LockReason.DisputeLost` (from Active, PastDue or Grace).
- `WebhookOutcome`.
- EF Core: `PaymentWebhookEvent.Outcome`, `ClaimedUntil` and `NextAttemptAt`; an `invoice_sequences` table and
  `context.AssignInvoiceNumberAsync(invoice, prefix)`, which draws the next number in the same save. Both need a
  migration.
- Provider plan and seat changes: `IPaymentPlanChange` (`ChangeSubscriptionAsync`, `CancelPendingChangeAsync`) with
  `ProviderSubscriptionChange`, `ProviderProration` (`ChargeNow`, `NextInvoice`, `NextPeriod`), `ProviderChangeResult`
  and `ProviderChangeStatus` (`Applied`, `AwaitingPayment`, `Scheduled`). Polar implements it.
- `ProviderSubscriptionState.Quantity` and `PendingChange` (`ProviderPendingChange`); Polar reads `seats` and
  `pending_update`.
- `ProviderPlanSync`: follows the price and seats the provider bills, including changes made in its portal. Hosting
  runs it on every event; a reconciliation reports the difference as drift.
- `IPaymentEventResolver`, for providers whose events need a call back before they can be applied; Hosting calls it
  after `MapEvent`.
- `PaymentCheckoutRequest.Quantity` (Polar sends it as `seats`), `PaymentPortalRequest.ProviderCustomerId`, and an
  `IdempotencyKey` on checkout, one-off checkout and refund requests, for providers that take one.
- App-store contracts (#16): `IPaymentStorePurchases` (`ConfirmPurchaseAsync`, `RestorePurchasesAsync`, with
  `StorePurchase`), `IPaymentEventConfirmation` (Hosting calls it after an event is applied and retries it), and
  `IPaymentEventReceiver.VerifyWebhookAsync` and `MapEventAsync` for providers that need a call to verify or read an
  event (default to the synchronous ones, so existing providers are unchanged; Hosting calls them).
- `IPaymentCustomerSubscriptions.ListCustomerSubscriptionsAsync(subscriberId)`, implemented by Polar (by external
  customer id) and Stripe (by the stamped metadata). Hosting's reconciliation uses it to find a first payment whose
  webhooks were all lost, binds it and applies it (`ReconcileReport.Recovered`,
  `SubscriptionHostingOptions.RecoverFirstPaymentsWithin`). (#16)
- EF Core: `FindBoundToAsync(provider, id)` finds a bound subscription through its indexed key, falling back to the
  full id for a row whose key 0.2 saved (Hosting uses it, so webhooks keep finding those); `WhereBoundTo` is the
  key-only query, and `RefreshProviderKeysAsync` rewrites keys saved by 0.2.
- New package `MasonLab.Subscriptions.Stripe`: checkouts (subscription and one-off, with quantity, coupons or
  promotion codes, Stripe Tax and tax-id collection), signed webhooks (secret rotation, replay window), events for
  subscriptions, paid invoices, one-off checkouts, refunds and disputes, refunds and disputes resolved to their invoice,
  portal and cancellation, plan and seat changes (charged now and held until paid, on the next invoice, or from the
  next period by a schedule), refunds, and price checks. Every POST carries an idempotency key, so failed calls are
  retried. `PaymentProviders.Stripe`.
  It is tested against recorded Stripe API answers and Stripe's documented webhook signing, but has not yet been run
  against a Stripe account, live or test mode: try it in test mode before taking payments.

### Fixed
- Polar per-seat subscriptions: seats and changes scheduled for the renewal (`pending_update`) are read, and a report
  that only adds or changes a scheduled change is no longer skipped as already applied (it is ordered by the pending
  update's time too). `ProviderPlanSync.ApplyPending` schedules the change on your subscription; Hosting runs it.
  Seat-based Polar prices read their bands (`ProviderProductPrice.SeatTiers`, `ProviderSeatTier`). (#15)

- Polar and Stripe calls that the resilience pipeline refuses (an attempt or total timeout, an open circuit) return
  `ProviderUnavailable` instead of throwing. (#16)
- A provider id longer than its column failed only at save time; `BindProvider` now refuses one longer than
  `Subscription.MaxProviderIdLength`. (#16)

### Changed
- Polar and Stripe check webhook signatures with
  [MasonLab.Webhooks.Signatures](https://www.nuget.org/packages/MasonLab.Webhooks.Signatures) (its Standard Webhooks
  and Stripe schemes), a new dependency of both packages. What they accept is unchanged. `PolarWebhookVerifier.Sign`
  and `StripeWebhookVerifier.Sign` now take a `DateTimeOffset` and return the headers to send, not the raw HMAC.
- Polar answers a 402 (declined plan-change payment) and a 409 (a change already held) with `Conflict`.
- Provider customer and subscription ids may be up to 1,024 characters (`Subscription.MaxProviderIdLength`, room for an
  app store's purchase token), and the unique `ProviderKey` holds a SHA-256 hash of `provider:id` (64 characters)
  rather than the pair itself, since a full id is too long for an index key on SQL Server and MySQL. Needs a migration;
  then run `RefreshProviderKeysAsync` once so lookups use the index (until then they fall back to the full id). (#16)
- `ProviderSubscriptionState.ModifiedAt` may be the time the connector read the subscription, for providers that keep
  no last-modified time.

## [0.2.0] - 2026-12-16

### Added
- Documentation in `docs/`, with Mermaid diagrams: a getting-started guide that walks one app from install to a
  paying subscriber, then a page per flow, linked in reading order: concepts, lifecycle, EF Core storage (setup for
  PostgreSQL, SQL Server, SQLite, MySQL and Oracle), base entity types, Polar, plans and prices, checkout, trials,
  webhooks, entitlements, renewals and the sweep, plan changes, cancellation, manual billing, refunds and disputes,
  and writing a payment provider.
- Documentation: a Requirements section in getting started and a troubleshooting page.
- Domain events: `Subscription`, `Invoice` and `Payment` raise an event on every change that succeeds
  (`SubscriptionActivated`, `SubscriptionRenewed`, `InvoicePaid`, `PaymentRecorded` and 16 more), for your own
  dispatcher. `Payment` is now an `AggregateEntity`.
- `ManualBilling.InvoiceUpgrade`, `RecordUpgradePayment` and `CompleteUpgrade`: an immediate upgrade billed by hand,
  less the unused time of the current period and account credit (`UpgradeInvoice` returns the excess credit).
- `ProviderPayments`: one invoice per paid provider order (`InvoiceOrder`, `RecordOrder`), the settle check
  (`CheckOrder`, `DiscountTaken`) and the refund check (`CheckRefund`).
- `Plan.Position` and `PricingOrder.Of`: the order plans are shown in.
- `SubscriptionError.RetryAt` and `ProviderRetryAfter`: when a throttled provider asked to be called again.
- EF Core: `SubscriptionModelOptions.SubscriberFilter`, a named query filter (`SubscriberFilterName`) that scopes
  subscriptions, invoices, payments and overrides to one subscriber; the sweep ignores it.
- EF Core: `SubscriptionModelOptions.ColumnNaming` (`AsIs` or `SnakeCase`).
- EF Core: `PlanFeatureLine` (table `plan_feature_lines`) for the lines of a plan's pricing card, with `PlanLineKind`.
- Polar: `PolarResilience`, added by `AddPolarPayments` in place of any default pipeline: reads retried once, POST and
  PATCH never, a 429 neither retried nor counted by the circuit breaker. Polar's `Retry-After` fills `RetryAt`.

### Changed
- `MasonLab.Subscriptions.Polar` depends on `Microsoft.Extensions.Http.Resilience`.
- Release steps moved from `CONTRIBUTING.md` to `RELEASING.md`; the docs now cover only what package users need.

### Fixed
- README: .NET badge (10 and 11), the provider interfaces' namespace, and a link to the docs.

## [0.1.1] - 2026-12-15

### Added
- `ManualBilling.SettleZeroTotal`: settles an open invoice whose total is zero (account credit or an intro price
  covered it) and moves the subscription, since there is no payment to record.
- `ProviderSubscriptionState.LocalSubscriptionId` and `ProviderOrder.LocalSubscriptionId`: your subscription id as the
  checkout stamped it, so the first event finds its subscription before it is bound. Polar fills both.

### Fixed
- A subscription set to cancel at period end that the provider reports ended now locks (`CanceledAtPeriodEnd`)
  instead of entering grace.
- `PolarOptions.ProviderName` (the name the Polar provider registers under) is now `"Polar"`, the same as
  `PaymentProviders.Polar`. It was `"polar"`, so a subscription bound with `PaymentProviders.Polar` did not resolve in
  `PaymentProviderRegistry`, which compares names exactly. If you stored `"polar"` in `Subscription.Provider` or
  `PaymentWebhookEvent.Provider`, update those rows to `"Polar"`.

## [0.1.0] - 2026-12-15

### Added
- `Subscription`: the state machine (Incomplete, Trialing, Active, PastDue, Grace, Locked) with every edge returning a
  `SubscriptionError` instead of throwing, cancellation at period end, scheduled plan and quantity changes, intro
  prices once per plan, contract terms, month-end billing anchors and provider-report ordering.
- `Plan` and `Price`: flat, volume-step, per-unit (graduated or whole-quantity bands) and one-off prices, intro offers,
  with quotes and quantity checks.
- `BillingPeriods`, `BillingCycle`, `Proration`, `InvoiceCharge`, `PlanChangePolicy`, `RenewalNotice` and
  `SubscriptionSchedule`: period ends, renewal basis, unused-time credit, upgrade/downgrade rules and the time-driven
  actions a sweep runs.
- Entitlements (`EntitlementResolver`, `EntitlementSet`): features and seats resolved from a plan, the price's seat scale, add-ons
  and expiring overrides, plus usage levels against a limit.
- `SubscriptionLifecycle` and `SubscriptionSweep`: apply a payment in any state, and run the action the schedule named.
- `Invoice`, `Payment` and `InvoiceNumber`: open/paid/void invoices with lines, numbering and normalized payment
  references.
- Manual billing (`ManualBilling`): invoices for the first and each renewed period, payments recorded by hand, and a
  `ManualPaymentProvider` for refunds paid out by hand.
- The payment-provider contract (checkout, event receiver, subscription control,
  refunds), `PaymentProviderRegistry` and `ProviderStateSync` for applying a provider's subscription state.
- Error codes (`SubscriptionErrorCodes`) are PascalCase, each value equal to its name (`Validation`, `NotFound`).
- The package ships four layer assemblies: `SharedKernel` (enums, results, constants), `Domain` (entities and value
  objects), `Application` (the rules across entities and the provider contract) and `Infrastructure` (provider
  registry, Manual provider). Each layer references only the ones inside it; one type per file, checked by tests.
- `Plan`, `Subscription` and `Invoice` derive from `AggregateEntity`, `Price` and `Payment` from `Entity`, from the
  `MasonLab.SharedKernel` package: version 7 ids, soft delete, audit columns and domain events. The EF Core mapping
  maps the audit and soft-delete columns.
- Targets net10.0 and net11.0; the only package dependency is `MasonLab.SharedKernel`; trim- and AOT-safe.
- New package `MasonLab.Subscriptions.EntityFrameworkCore`: `ApplySubscriptionModel` maps every type onto your own
  `DbContext` (schema, table prefix and JSON column type configurable); `UseSubscriptions()` adds a portable revision
  concurrency token, dropped automatically when you map your database's own (xmin, rowversion); leased sweep claims
  (`ClaimDueAsync`); and a webhook inbox on your context factory that drops redeliveries
  (`ReceiveAsync`). No hand-written SQL. Tested on PostgreSQL, SQL Server, MySQL, Oracle
  and SQLite.
- New package `MasonLab.Subscriptions.Polar`: checkouts and one-off checkouts stamped with your ids, Standard Webhooks
  verification with secret rotation, event mapping (subscriptions, paid orders, refunds, disputes), customer portal,
  cancel at period end, refunds and product reads, over a small typed `HttpClient` (`AddPolarPayments`). Trim- and
  AOT-safe.
- Public API tracking (PublicApiAnalyzers), XML docs on every public member, Source Link, symbol packages (`.snupkg`),
  deterministic CI builds, package README and icon.

[Unreleased]: https://github.com/masonlab-one/subscriptions/compare/v0.9.0...HEAD
[0.9.0]: https://github.com/masonlab-one/subscriptions/compare/v0.8.0...v0.9.0
[0.8.0]: https://github.com/masonlab-one/subscriptions/compare/v0.7.0...v0.8.0
[0.7.0]: https://github.com/masonlab-one/subscriptions/compare/v0.6.0...v0.7.0
[0.6.0]: https://github.com/masonlab-one/subscriptions/compare/v0.5.0...v0.6.0
[0.5.0]: https://github.com/masonlab-one/subscriptions/compare/v0.4.0...v0.5.0
[0.4.0]: https://github.com/masonlab-one/subscriptions/compare/v0.3.0...v0.4.0
[0.3.0]: https://github.com/masonlab-one/subscriptions/compare/v0.2.0...v0.3.0
[0.2.0]: https://github.com/masonlab-one/subscriptions/compare/v0.1.1...v0.2.0
[0.1.1]: https://github.com/masonlab-one/subscriptions/compare/v0.1.0...v0.1.1
[0.1.0]: https://github.com/masonlab-one/subscriptions/releases/tag/v0.1.0
