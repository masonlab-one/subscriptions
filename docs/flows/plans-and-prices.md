# Plans and prices

_Step 8 of 21 in the [reading order](../README.md#reading-order)._

A `Plan` is what a subscriber chooses: its name, trial, grace and money-back days. A `Price` is what the plan costs in
one currency and interval. A plan has as many prices as you sell it in: monthly and yearly, USD and PKR, or one per seat
band.

```mermaid
flowchart LR
    Plan["Plan: Pro<br/>TrialDays 14, GraceDays 7"] --> M["Price: USD monthly 29"]
    Plan --> Y["Price: USD yearly 290"]
    Plan --> P["Price: PKR monthly 7,999"]
    Plan --> S["Price: USD monthly per seat<br/>20 for 3 seats, then 8 each"]
```

## Plans

```csharp
var pro = new Plan("Pro") { TrialDays = 14, GraceDays = 7, MoneyBackDays = 30 };
```

| Property | Meaning |
| --- | --- |
| `Name` | What subscribers see; 1 to 200 characters (`Plan.MaxNameLength`) |
| `TrialDays` | Free days a new subscription starts with; 0 for none. See [Trials](trials.md) |
| `GraceDays` | Full access after a trial ends unpaid or payment retries run out; 0 locks at once |
| `MoneyBackDays` | How long after a payment the subscriber may ask for a refund; 0 for none |
| `Position` | Where the plan is shown among the others; lower first. Default 0 |

`PricingOrder.Of(plans)` puts plans in display order: by `Position`, then by name (ordinal, the same in every culture),
then by id, so a pricing page and a report list them the same way every time.

With the EF Core package, each plan can also carry the lines of its pricing card as `PlanFeatureLine` rows:
`Position` (unique per plan), `Kind` (`PlanLineKind.Included`, `Excluded` or `Limit`), `Text` (up to 200 characters),
an optional `Tooltip` and an optional `EntitlementKey` that ties the line to a feature or seat grant. They are display
text only: what a subscriber may use still comes from [Entitlements](entitlements.md).

`pro.Retire()` stops new subscribers choosing the plan; everyone on it keeps it (`IsRetired`). What a plan entitles
(features, seats, limits) is not on the plan: see [Entitlements](entitlements.md).

## Pricing models

Every factory returns a `Result<Price>`: bad terms (a currency that is not three letters, a negative amount, an
interval that is not `Monthly` or `Yearly`) come back as a validation error naming the field, not an exception.

`Price.PricingModel` is one of four `PricingModel` values:

| Model | Factory | Bills |
| --- | --- | --- |
| `Flat` | `Price.Create(planId, currency, interval, amount)` | One amount per period |
| `VolumeStep` | `Price.CreateStep(planId, currency, interval, amount, quantity)` | One amount per period for a fixed quantity |
| `PerUnit` | `Price.CreatePerUnit(planId, currency, interval, baseAmount, terms)` | A base amount, then per unit beyond it |
| `OneOff` | `Price.CreateOneOff(planId, currency, amount)` | Once; never a subscription's price |

Amounts are in major units (`29m` is 29 dollars) and the currency is stored upper case.

### Flat

```csharp
var monthly = Price.Create(pro.Id, "USD", BillingInterval.Monthly, 29m).Value!;
var yearly = Price.Create(pro.Id, "USD", BillingInterval.Yearly, 290m).Value!;
```

### Volume steps

A step sells a fixed quantity of the plan's scale (seats, projects, storage) for one amount. Offer several steps as
separate prices, and the subscriber picks one:

```csharp
var team10 = Price.CreateStep(pro.Id, "USD", BillingInterval.Monthly, 49m, quantity: 10).Value!;
var team25 = Price.CreateStep(pro.Id, "USD", BillingInterval.Monthly, 99m, quantity: 25).Value!;
```

The step's `Quantity` becomes the plan's limit for that subscriber through `PlanScale.For(key, price, quantity)`; see
[Entitlements](entitlements.md). Moving between steps is a plan change: see [Plan changes](plan-changes.md).

### Per unit

A per-unit price has a base amount that covers some units, then charges each unit beyond them. The subscription holds
the count in `Quantity`.

```csharp
// 20 a month covers 3 seats; each seat after that is 8. At least 1 seat, at most 50.
var perSeat = Price.CreatePerUnit(pro.Id, "USD", BillingInterval.Monthly, baseAmount: 20m,
    new PriceUnitTerms(UnitAmount: 8m, IncludedUnits: 3, MinUnits: 1, MaxUnits: 50, BandMode: null, Bands: [])).Value!;
```

For a lower unit amount at higher counts, use bands instead of `UnitAmount`. The first band starts right after the
included units, each band starts after the one before it, and a price takes up to 20 bands (`Price.MaxBands`):

```csharp
var banded = Price.CreatePerUnit(pro.Id, "USD", BillingInterval.Monthly, baseAmount: 20m,
    new PriceUnitTerms(UnitAmount: null, IncludedUnits: 3, MinUnits: 1, MaxUnits: null,
        BandMode: PriceBandMode.Graduated,
        Bands: [new PriceBand(FromUnits: 4, UnitAmount: 8m), new PriceBand(FromUnits: 11, UnitAmount: 6m)])).Value!;
```

`BandMode` decides how the bands apply:

| Mode | 15 seats on the price above | Total |
| --- | --- | --- |
| `Graduated` | 20 base, seats 4 to 10 at 8 (56), seats 11 to 15 at 6 (30) | 106 |
| `WholeQuantity` | 20 base, all 12 extra seats at the band 15 falls in, 6 (72) | 92 |

### One-off

```csharp
var setupFee = Price.CreateOneOff(pro.Id, "USD", 99m).Value!;
```

A one-off price is sold with its own checkout and never renews; `BillsEvery` is null and it takes no intro offer. See
[One-off purchases](checkout.md#one-off-purchases).

## Quoting a quantity

Show the subscriber what they will pay before they buy or change seats:

```csharp
if (perSeat.CheckQuantity(seats) is { } refused) { return Problem(refused); }   // "Choose between 1 and 50 units."

var quote = banded.Quote(15);
// quote.BaseAmount 20, quote.Amount 106
// quote.Lines: (FromUnits 4, Units 7, UnitAmount 8, Amount 56), (FromUnits 11, Units 5, UnitAmount 6, Amount 30)
```

| Member | Use |
| --- | --- |
| `Quote(quantity)` | A `PriceQuote`: the base amount, each band's share (`PriceQuoteLine`) and the total, unrounded |
| `AmountFor(quantity)` | Just the total; the amount for any other model |
| `CheckQuantity(quantity)` | Why a count is not allowed, or null; a non-per-unit price refuses any quantity |
| `FitQuantity(quantity)` | The count clamped into `MinUnits` and `MaxUnits` (used when moving to this price) |
| `DefaultQuantity` | The count a new subscription holds when it names none: `MinUnits`, or 1 |
| `IsPerUnit`, `IsOneOff`, `BillsEvery` | What kind of price it is, and its renewal interval |

Amounts are unrounded: round to the currency's minor units when you show or charge them
(`CurrencyMinorUnits`, see [Concepts](concepts.md)).

## Introductory prices

An intro price is a lower amount for the first paid periods, for subscribers who never held the plan:

```csharp
// 9 a month for the first 3 months; a discount may run at most 12 months.
var refused = monthly.SetIntro(amount: 9m, periods: 3, maxMonths: 12,
    providerDiscountIds: new Dictionary<string, string> { [PaymentProviders.Polar] = "polar-discount-id" });

monthly.SetIntro(null, null, maxMonths: 12);   // clears it
```

- The amount is zero or more and below the price's `Amount`; the periods run from 1 to `MaxIntroPeriods(maxMonths)`,
  which counts in the price's own periods (12 months is 12 monthly periods or 1 yearly one).
- `providerDiscountIds` links the offer to each online provider's discount, so the provider charges the same.
- A subscription keeps the terms it was granted when you change them later.

At checkout, `subscription.GrantIntro(price)` grants the terms to a new subscription; `IsIntroEligible(planId)` is false
for any plan it ever held, a trial included. Manual billing bills the intro amount automatically while
`HasIntroLeft`, and leaving the plan forfeits the rest (`ForfeitIntro`). See [Checkout](checkout.md) and
[Plan changes](plan-changes.md#introductory-prices).

- On a per-unit price, the intro amount takes the place of the base `Amount`; units beyond the included ones bill in
  full (`subscription.IntroAmountFor(price, units)`). Say the base is 1,000 with 3 units included and 200 per extra
  unit, and the intro amount is 500: 10 units bill 500 + 7 × 200 = 1,900.
- The terms follow a price that replaces the one granted: a new price of the same plan, interval and currency (after
  a price rise, say) still bills the periods left (`subscription.IntroAppliesTo(price)`). A price of another interval
  or currency does not. Terms granted before version 0.6 follow only their own price.

## Linking prices to a provider

An online provider sells its own product for each of your prices. Link them once:

```csharp
var product = await checkout.GetProductAsync("polar-product-id", ct);   // checks it exists and is not archived
monthly.SetProviderPriceIds(new Dictionary<string, string> { [PaymentProviders.Polar] = "polar-product-id" });
```

`GetProductAsync` returns a `ProviderProduct`: its `Name`, `IsArchived`, `IsRecurring`, `Interval` (null for a cycle
the engine does not bill, with `Cycle` naming it) and live `Prices` (each a `ProviderProductPrice`: currency and amount
in minor units). Compare them
with your price before saving the link, so a monthly price is never linked to a yearly product. Ids are up to 128
characters (`Price.MaxProviderPriceIdLength`); Manual needs no link.

## Changing a price

A price's amount never changes once created, so existing subscribers keep what they agreed to. To raise a price:

1. Create a new price with the new amount and link it to the provider.
2. `oldPrice.Archive()`: subscribers on it keep it; new ones cannot choose it (`IsArchived`).
3. Move existing subscribers when you decide to, with a [plan change](plan-changes.md) at their renewal.

## Invoice lines

Every invoice the engine writes lists `InvoiceLine`s, so the subscriber sees how the total was reached:

`Kind` is an `InvoiceLineKind`:

| `Kind` | Written for |
| --- | --- |
| `Charge` | The price's charge for the period (per-unit: `Quantity` units at `UnitAmount`) |
| `UnusedTimeCredit` | The unused part of the previous period on an upgrade, negative |
| `AccountCredit` | Account credit applied, negative |
| `AddOn` | An add-on you bill, for instance on a renewal's `ExtraLines`; nothing in these packages writes it |
| `Overage` | Reserved for usage billing; nothing in these packages writes it |
| `Discount` | A reduction you add, such as a coupon, negative; nothing in these packages writes it |

`UnitAmount` is before the line's discount and `Amount` after it, so `Amount` is `Quantity` x `UnitAmount` less
`DiscountAmount`. `DiscountLabel` says what came off (an intro price reads "Introductory price"), and `IntroPeriod` with
`IntroPeriods` show "period 2 of 3". Credits are negative, and the invoice's `Total` is the sum of its lines.

---

<!-- nav -->

- Previous: [Stripe](stripe.md)
- [Documentation home](../README.md)
- Next: [Checkout and first payment](checkout.md)
