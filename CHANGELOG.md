# Changelog

All notable changes to this project are recorded here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html). From 1.0.0 on, a breaking change to the public API (tracked
in `PublicAPI.*.txt`) needs a new major version.

## [Unreleased]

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

[Unreleased]: https://github.com/masonlab-one/subscriptions/compare/v0.2.0...HEAD
[0.2.0]: https://github.com/masonlab-one/subscriptions/compare/v0.1.1...v0.2.0
[0.1.1]: https://github.com/masonlab-one/subscriptions/compare/v0.1.0...v0.1.1
[0.1.0]: https://github.com/masonlab-one/subscriptions/releases/tag/v0.1.0
