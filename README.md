<p align="center"><img src="https://raw.githubusercontent.com/masonlab-one/subscriptions/main/assets/logo.png" alt="MasonLab" width="96"></p>

# MasonLab.Subscriptions

[![CI](https://github.com/masonlab-one/subscriptions/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/masonlab-one/subscriptions/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/vpre/MasonLab.Subscriptions?label=NuGet)](https://www.nuget.org/packages/MasonLab.Subscriptions)
[![NuGet downloads](https://img.shields.io/nuget/dt/MasonLab.Subscriptions?label=downloads)](https://www.nuget.org/packages/MasonLab.Subscriptions)
[![.NET](https://img.shields.io/badge/.NET-10.0%20%7C%2011.0-512BD4)](https://dotnet.microsoft.com/)
[![License: MIT OR Apache-2.0](https://img.shields.io/badge/license-MIT%20OR%20Apache--2.0-blue)](https://github.com/masonlab-one/subscriptions#licence)
[![Docs](https://img.shields.io/badge/docs-docs.masonlab.one-2563EB)](https://docs.masonlab.one/packages/subscriptions/)

A subscription billing engine for .NET that does no I/O.

Every SaaS ends up writing the same rules: when a trial ends, how long a failed payment keeps access, whether a
downgrade waits for renewal, what the 31st of the month renews to in February, how many API calls the plan allows this
period. Payment providers own the money but not those rules, and the rules are where the bugs are.

`MasonLab.Subscriptions` is those rules as plain C#: a state machine, prices, billing periods, plan-change policy, a
renewal and reminder schedule, and entitlements (features and seats). It never reads a clock, a database or the
network. You pass every instant in, store the objects however you like, and call your payment provider yourself.

## Documentation

Every flow (checkout, trials, renewals and the sweep, plan changes, cancellation, manual billing, refunds, webhooks,
Polar, Stripe, entitlements, EF Core storage, running it in the background) has its own page with diagrams in
[docs](https://github.com/masonlab-one/subscriptions/blob/main/docs/README.md).

## Packages

| Package | What it adds | Depends on |
| --- | --- | --- |
| `MasonLab.Subscriptions` | The rules: state machine, prices, periods, plan changes, schedule, entitlements, invoices, manual billing and the payment-provider contract. No I/O. | nothing |
| `MasonLab.Subscriptions.EntityFrameworkCore` | One call maps everything onto your own `DbContext`, plus optimistic concurrency, sweep claims and a webhook inbox. Tested on PostgreSQL, SQL Server, MySQL, Oracle and SQLite. | EF Core (relational) |
| `MasonLab.Subscriptions.Polar` | [Polar](https://polar.sh) checkouts, webhooks, portal, cancellation, plan and seat changes, refunds and product checks. | `Microsoft.Extensions.Http`, `MasonLab.Webhooks.Signatures` |
| `MasonLab.Subscriptions.Stripe` | [Stripe](https://stripe.com) checkouts, webhooks, portal, cancellation, plan and seat changes, refunds and price checks. | `Microsoft.Extensions.Http`, `MasonLab.Webhooks.Signatures` |
| `MasonLab.Subscriptions.Hosting` | The background work on the EF Core tables: webhook receipt and processing with retries, an unmatched list and replay; the sweep; daily reconciliation; provider health. Run it from its built-in worker or from your own queue. | EF Core package, `Microsoft.Extensions.Hosting.Abstractions` |
| `MasonLab.Subscriptions.Dashboard` | A read-only dashboard served by your app: subscribers and states, renewals, invoices, payments, providers and webhooks. No Node needed. Other packages can add pages to it. | Hosting package, ASP.NET Core |

```sh
dotnet add package MasonLab.Subscriptions
dotnet add package MasonLab.Subscriptions.EntityFrameworkCore   # optional
dotnet add package MasonLab.Subscriptions.Polar                 # optional
dotnet add package MasonLab.Subscriptions.Stripe                # optional
dotnet add package MasonLab.Subscriptions.Hosting               # optional
dotnet add package MasonLab.Subscriptions.Dashboard             # optional
```

All six target .NET 10 and 11. The core, Polar and Stripe packages are trim- and AOT-safe.

## Layout

The core package ships four assemblies, one per layer, and each layer only references the ones inside it:

| Assembly | Holds | Namespaces |
| --- | --- | --- |
| `MasonLab.Subscriptions.SharedKernel` | Enums, `Result<T>`, `SubscriptionError` and its codes, provider names, currency minor units | `.SharedKernel.Enums`, `.Results`, `.Constants` |
| `MasonLab.Subscriptions.Domain` | `Plan`, `Price`, `Subscription`, `Invoice`, `Payment` and their value objects | `.Domain.Entities`, `.ValueObjects` |
| `MasonLab.Subscriptions.Application` | The rules that work across entities: billing periods, lifecycle and schedule, plan changes, invoices and manual billing, entitlements, the payment-provider contract | `.Application.<Area>.Services`, `.Models`, `.Interfaces` |
| `MasonLab.Subscriptions.Infrastructure` | `PaymentProviderRegistry` and the Manual provider | `.Infrastructure.Payments` |

The EF Core package is the persistence adapter (`.EntityFrameworkCore.Domain.Entities` for its own rows,
`.EntityFrameworkCore.Persistence.*` for mappings and extensions), the Polar and Stripe packages are payment
adapters, and the Hosting package keeps its layers in folders (`.Hosting.Application` for its contracts and
services, `.Infrastructure` for the worker and registration, `.Persistence` for the EF Core stores and runners). Every
type lives in its own file, named after it, and the layer rules are checked by tests.

### Base entity types

`Plan`, `Subscription` and `Invoice` derive from `AggregateEntity`, and `Price` and `Payment` from `Entity`, both from
[MasonLab.SharedKernel](https://github.com/masonlab-one/shared-kernel). That gives them a time-ordered (version 7)
`Guid` id, soft delete (`IsDeleted`), audit columns (`CreatedBy`, `CreatedAt`, `UpdatedBy`, ...) and, on the aggregates,
a list of domain events. Build your own entities on the same types, and one save interceptor written against
`IAuditableEntity` and `IHasDomainEvents` covers the engine's entities and yours alike.

## Quick start

```csharp
using MasonLab.Subscriptions.Application.Billing.Models;
using MasonLab.Subscriptions.Application.Billing.Services;
using MasonLab.Subscriptions.Application.Entitlements.Services;
using MasonLab.Subscriptions.Application.Lifecycle.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.SharedKernel.Enums;

var now = DateTime.UtcNow;

var pro = new Plan("Pro") { TrialDays = 14, GraceDays = 7 };
var monthly = Price.Create(pro.Id, "USD", BillingInterval.Monthly, 29m).Value!;

var subscription = new Subscription("org-42", pro.Id, monthly.Id);
subscription.StartTrial(now, now.AddDays(pro.TrialDays));       // null: the edge exists
subscription.Activate(now, BillingPeriods.End(now, BillingInterval.Monthly));

var entitlements = EntitlementResolver.Resolve(
    plan: [EntitlementGrant.Feature("reports"), EntitlementGrant.Seats(5)],
    overrides: [],
    now: now);

var due = SubscriptionSchedule.DueAction(subscription, openInvoiceDueAt: null, BillingDials.Defaults, now);
```

Transitions return a `SubscriptionError` (code `Validation` or `Conflict`) instead of throwing, and a refused
transition changes nothing. The subscriber is any string id: an organization, a tenant, a team or a user.

## The state machine

| From | Edge | To | Notes |
| --- | --- | --- | --- |
| Incomplete | `StartTrial` | Trialing | |
| Incomplete, Trialing, Grace | `Activate` | Active | Starts a paid period. |
| Active | `MarkPastDue` | PastDue | A payment failed; access stays full. |
| PastDue | `Recover` | Active | |
| Trialing, PastDue | `EnterGrace` | Grace | Access is `Grace` until `GraceEndsAt`. |
| Grace | `Lock(GraceEnded)` | Locked | |
| Active (cancelling) | `Lock(CanceledAtPeriodEnd)` | Locked | |
| Active, PastDue, Grace | `Lock(ContractTermEnded)` | Locked | Only with a contract term set. |
| any but Locked | `End` | Locked | Ended now, for example by a refund. |
| Locked | `Unlock` | Active | A new paid period. |
| Active | `Cancel` / `UndoCancel` | Active | Cancels at the period end; cancelling an Incomplete one ends it now. |
| Active (not cancelling) | `Renew` | Active | Advances the period and the cycle. |
| Active | `RestartCycle` | Active | Re-anchors on an upgrade day. |
| Trialing | `ExtendTrial` | Trialing | |

Access follows the state: Trialing, Active and PastDue give `Full`, Grace gives `Grace`, Incomplete and Locked give
`Locked`. Every edge bumps `EntitlementVersion`, which you can use as a cache key.

## What else is in the box

- **Prices**: flat, volume step (`CreateStep`), per unit with graduated or whole-quantity bands (`CreatePerUnit`) and
  one-off. Intro offers that a subscriber gets once per plan.
- **Billing periods**: monthly and yearly ends that keep the 31st (Jan 31, Feb 28, Mar 31), unused-time proration in a
  currency's minor units, and `InvoiceCharge` to apply credits.
- **Plan changes**: `PlanChangePolicy.Decide` says whether a change applies now, waits for payment, waits for renewal or
  is refused. Upgrades can apply now; downgrades wait for renewal. A yearly price counts as a twelfth a month.
- **Schedule**: `SubscriptionSchedule` names the action a background sweep should run (trial end, grace end, renewal,
  overdue invoice, contract end, reminders) and when to look next. Reminder lead times are in `BillingDials`.
- **Entitlements**: `EntitlementResolver` combines a plan's features and seats with the seats bought through the
  price, add-ons and expiring operator overrides. `UsageLevels` turns seat use into Normal, Warning or Reached, and
  says when to alert.
- **Lifecycle**: `SubscriptionLifecycle.Pay` applies a payment whatever state the subscription is in (start, renew,
  recover, unlock), and `SubscriptionSweep.Apply` runs the action `SubscriptionSchedule` named.
- **Invoices and payments**: `Invoice` (open, paid, void; numbered once, `INV-000042` style) and `Payment`, whose
  reference is normalized so the same bank transfer can't be recorded twice.
- **Providers**: a subscription records which provider collects it (`Manual` by default) and the provider's customer
  and subscription ids, and orders provider webhooks so an older report never overwrites a newer one.

## Manual billing

For customers who pay by bank transfer, cash or cheque, with no payment provider at all:

```csharp
using MasonLab.Subscriptions.Application.Invoices.Services;

var invoice = ManualBilling.InvoiceFirstPeriod(subscription, pro, monthly, issuedAt: now, dueDays: 7).Value!;
invoice.AssignNumber(InvoiceNumber.Format("INV-", nextSequence));

// Later, when the transfer arrives:
var payment = ManualBilling.RecordPayment(subscription, invoice, 29m, "bank-transfer", "TRX-88231", receivedAt: now);

// Each period, when the sweep says Renewal:
var next = ManualBilling.Renew(subscription, pro, monthly, issuedAt: now, dueDays: 7);
```

Recording a payment activates (or renews, recovers, unlocks) the subscription for the invoiced period. A partial
payment is refused, and an intro price is used up when its invoice is issued.

## Storage with EF Core

```csharp
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;

protected override void OnModelCreating(ModelBuilder modelBuilder) =>
    modelBuilder.ApplySubscriptionModel(o =>
    {
        o.Schema = "billing";
        o.JsonColumnType = "jsonb";   // PostgreSQL; leave null elsewhere
    });

services.AddDbContextFactory<AppDbContext>(o => o
    .UseNpgsql(connectionString)      // or UseSqlServer, UseMySQL, UseOracle, UseSqlite
    .UseSubscriptions());
```

That maps plans, prices, subscriptions, invoices, payments, plan grants, subscriber overrides and payment webhook
events into your own context and migrations. On top of it:

- **Concurrency**: every save of a subscription bumps a portable revision, so two writers can't both win
  (`DbUpdateConcurrencyException`). Map your database's own token instead and the revision is dropped automatically
  (see the recipes below).
- **Sweeps**: `context.ClaimDueAsync(now, lease, take)` claims due subscriptions with a lease, so several app instances
  can run the same background sweep without doing the same work twice.
- **Webhooks**: `contexts.ReceiveAsync(provider, envelope, receivedAt)` stores a delivery once and returns null for a
  redelivery, so each event is handled once.

The webhook inbox takes your `IDbContextFactory` and runs on a context of its own, so it never saves your pending
changes. No SQL is hand-written: everything goes through EF Core.

The audit columns are mapped but not filled: set `CreatedBy` (and `UpdatedBy` on changes) in your own save
interceptor, as you do for your other entities. `CreatedBy` is required, and Oracle stores an empty string as NULL, so
there an unfilled `CreatedBy` fails the save. No soft-delete query filter is added either: add your own with
`HasQueryFilter` if you use `IsDeleted`.

### Databases

| Database | EF Core provider | Tested on |
| --- | --- | --- |
| PostgreSQL | `Npgsql.EntityFrameworkCore.PostgreSQL` | .NET 10, 11 |
| SQL Server | `Microsoft.EntityFrameworkCore.SqlServer` | .NET 10, 11 |
| SQLite | `Microsoft.EntityFrameworkCore.Sqlite` | .NET 10, 11 |
| MySQL | `MySql.EntityFrameworkCore` | .NET 10 (no EF Core 11 provider yet) |
| Oracle | `Oracle.EntityFrameworkCore` | .NET 10 (no EF Core 11 provider yet) |

CI runs every test against each of them.

### Recipes

Your database's own concurrency token, in place of the portable revision (map it after `ApplySubscriptionModel`):

```csharp
// PostgreSQL: a uint row version maps to the xmin system column.
modelBuilder.Entity<Subscription>().Property<uint>("Version").IsRowVersion();

// SQL Server: a rowversion column.
modelBuilder.Entity<Subscription>().Property<byte[]>("RowVersion").IsRowVersion();
```

History of every subscription change with temporal tables (SQL Server only). Name the period columns yourself, since
EF Core's defaults clash with the subscription's own `PeriodStart` and `PeriodEnd`:

```csharp
modelBuilder.Entity<Subscription>().ToTable(t => t.IsTemporal(h =>
{
    h.HasPeriodStart("ValidFrom");
    h.HasPeriodEnd("ValidTo");
}));
```

## Polar

```csharp
services.AddOptions<PolarOptions>().BindConfiguration("Polar");
services.AddPolarPayments();
```

Set `AccessToken` and `WebhookSecret` from your secret store (`Sandbox = true` for Polar's sandbox). Then:

```csharp
var registry = new PaymentProviderRegistry(serviceProvider.GetServices<IPaymentProvider>());
var polar = registry.Resolve<IPaymentEventReceiver>(PaymentProviders.Polar).Value!;

// In your webhook endpoint, with the raw body:
var envelope = polar.VerifyWebhook(new PaymentWebhookDelivery(headers, body));
if (envelope.IsSuccess && await contexts.ReceiveAsync(PaymentProviders.Polar, envelope.Value!, now) is not null)
{
    var facts = polar.MapEvent(envelope.Value!).Value!;
    // facts.Kind: Subscription, OrderPaid, OneOffOrderPaid, Refund or Dispute. For Subscription, read the current
    // state back with GetSubscriptionAsync and apply it with ProviderStateSync.Apply.
}
```

- Checkouts stamp the subscriber, price and subscription as metadata, and the subscriber id becomes the Polar
  customer's external id, so every event finds its records without a lookup table.
- Webhooks are verified with Standard Webhooks (HMAC-SHA256, constant-time compare, a 5-minute replay window). A
  previous secret keeps working during a rotation until you clear it.
- Every call is bounded by `CallTimeout`, and failures come back as errors, never exceptions: `ProviderUnavailable`
  (down, throttled, 5xx: retry later), `ProviderSetup` (token or scope: tell an operator), `Conflict` (Polar refused
  the request; `FieldErrors` names the fields) or `NotFound`.
- `AddPolarPayments` adds Polar's own resilience pipeline: reads are retried once, POSTs and PATCHes never (Polar has
  no idempotency key, so a retried checkout or refund can happen twice), and a 429 comes back at once with `RetryAt`
  set from Polar's `Retry-After`.

## Stripe

```csharp
services.AddOptions<StripeOptions>().BindConfiguration("Stripe");
services.AddStripePayments();
```

Set `SecretKey` and `WebhookSecret` from your secret store (a test-mode key for Stripe's test mode), and set the
webhook endpoint to the API version in `StripeOptions.ApiVersion`. It is used like Polar, with
`PaymentProviders.Stripe`. Every POST carries an idempotency key, so failed calls are retried safely; a refund or
dispute is resolved to the invoice it was paid under. See
[Stripe](https://github.com/masonlab-one/subscriptions/blob/main/docs/flows/stripe.md).

## Not included (yet)

Metered usage quotas and overage billing, add-ons, coupons and discounts beyond an intro price, tax calculation, and
app-store providers (Apple, Google Play); the contracts for one (`IPaymentStorePurchases`, `IPaymentEventConfirmation`)
are in place.
Providers other than Manual, Polar and Stripe can be added by implementing the roles in
`MasonLab.Subscriptions.Application.Interfaces`; see
[Writing a payment provider](https://github.com/masonlab-one/subscriptions/blob/main/docs/flows/providers.md).

## Licence

Licensed under either of [Apache License, Version 2.0](https://github.com/masonlab-one/subscriptions/blob/main/LICENSE-APACHE)
or [MIT license](https://github.com/masonlab-one/subscriptions/blob/main/LICENSE-MIT) at your option.

Contributions need a signed [Contributor License Agreement](https://github.com/masonlab-one/subscriptions/blob/main/CLA.md);
see [CONTRIBUTING](https://github.com/masonlab-one/subscriptions/blob/main/CONTRIBUTING.md).
