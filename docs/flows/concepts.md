# Concepts

_Step 2 of 21 in the [reading order](../README.md#reading-order)._

## Packages

| Package | Role |
| --- | --- |
| `MasonLab.Subscriptions` | The engine: entities, pricing, the lifecycle rules, invoices, the payment provider contract and the Manual provider. |
| `MasonLab.Subscriptions.EntityFrameworkCore` | Storage on your own `DbContext`. |
| `MasonLab.Subscriptions.Polar` | The Polar payment provider. |
| `MasonLab.Subscriptions.Stripe` | The Stripe payment provider. |
| `MasonLab.Subscriptions.Hosting` | Runs webhook processing, the sweep and reconciliation in the background, on the EF Core tables. |
| `MasonLab.Subscriptions.Dashboard` | A read-only [dashboard](dashboard.md) served by your ASP.NET Core app. |
| `MasonLab.SharedKernel` | Base entity types the engine's entities derive from (installed with the engine). |

Every namespace starts with `MasonLab.Subscriptions`; your editor adds the `using` lines as you type a type name.

```mermaid
flowchart LR
    app[Your app] --> ef[EntityFrameworkCore]
    app --> polar[Polar]
    app --> stripe[Stripe]
    app --> core[MasonLab.Subscriptions]
    ef --> core
    polar --> core
    stripe --> core
    core --> kernel[MasonLab.SharedKernel]
```

## Entities

| Entity | What it is |
| --- | --- |
| `Plan` | What subscribers choose: name, trial, grace and money-back days, display position, retired flag. |
| `Price` | What a plan costs in one currency and interval: flat, volume step, per unit (with bands) or one-off; an optional intro offer. |
| `Subscription` | One subscriber on one plan: state, period, cycle anchor, pending changes, cancellation, provider binding. |
| `Invoice` | A bill for a period or a one-off purchase: lines, total, open/paid/void, a number assigned once. |
| `Payment` | Money received against an invoice, with a normalized reference so the same transfer is never recorded twice. |

The subscriber is any string id: an organization, a tenant, a team or a user. The engine never looks it up.

`Subscription`, `Invoice` and `Payment` raise domain events as they change, for your own dispatcher; see
[Subscription lifecycle](lifecycle.md#domain-events).

## Results, not exceptions

Every rule that can say no returns a `SubscriptionError` (or a `Result<T>` carrying one) and changes nothing when it
refuses. Exceptions are only for programming mistakes, such as a null argument.

```csharp
if (subscription.Cancel(now) is { } refused)
{
    return Results.Problem(refused.Message, statusCode: refused.Code == SubscriptionErrorCodes.Conflict ? 409 : 400);
}
```

Error codes are PascalCase constants in `SubscriptionErrorCodes`, each equal to its name: `Validation`, `Conflict`,
`NotFound`, `Unauthorized`, `ProviderUnavailable`, `ProviderSetup`, `NotSupported`. A `ProviderUnavailable` error may carry
`RetryAt`, the time the provider asked to be called again. `ProviderStatusCode` is the HTTP status the provider refused
with, when its connector says (Polar's does).

## Time

Every method takes the instant it runs at (`now`, `paidAt`, `issuedAt`) as a UTC `DateTime`. The engine never reads the
clock, so tests are exact and a sweep can replay a past instant. Take the time from an injected `TimeProvider`.

## Money

Amounts are `decimal` in major units (29.00 USD). Rounding follows each currency's minor units (`CurrencyMinorUnits`:
two for USD, zero for JPY, three for KWD). Providers report minor units (`NetAmountMinor`); convert with
`CurrencyMinorUnits.FromMinor` before comparing. The other way, `ToMinor(amount, currency)` rounds and converts for a
provider, `Round(amount, currency)` rounds to the currency's units (half away from zero), and
`FormatInvariant(amount, currency)` gives the same text whatever the request's culture, such as `209,090.70 PKR`, for
records and logs.

Dates are UTC `DateTime`s. `BillingPeriods.End(start, interval)` adds one period; the overload that takes the billing
anchor keeps a month-end anchor (the 31st) from sliding to a shorter month's day for good.
`BillingPeriods.IsSameBoundary(a, b)` and `IsLater(a, b)` compare period boundaries within one second
(`SameBoundaryTolerance`), so a provider's timestamp a few milliseconds off yours names the same boundary.

---

<!-- nav -->

- Previous: [Getting started](../getting-started.md)
- [Documentation home](../README.md)
- Next: [Subscription lifecycle](lifecycle.md)
