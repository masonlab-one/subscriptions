# Entitlements

_Step 11 of 17 in the [reading order](../README.md#reading-order)._

Entitlements answer "may this subscriber use this?". The engine resolves them from the plan, the price in force,
add-ons and operator overrides into an `EntitlementSet`: a list of feature keys and a seat limit. It does not count
usage or enforce anything: your code checks the set.

```mermaid
flowchart LR
    plan[Plan grants<br/>features, seat limit] --> r[EntitlementResolver.Resolve]
    scale[Price scale<br/>step quantity or units] --> r
    addons[Add-ons<br/>features, extra seats] --> r
    ovr[Overrides<br/>unexpired only] --> r
    base[Baseline features] --> r
    r --> set[EntitlementSet<br/>Features, SeatLimit]
```

## Grants

Each grant has an `EntitlementKind`, `Feature` or `Seats`. `EntitlementGrant.Feature("reports")` switches a feature on.
`EntitlementGrant.Seats(5)` is a seat limit on a plan,
or extra seats on an add-on or override. An override can expire (`ExpiresAt`); expired ones are ignored (`grant.IsActive(now)`).

With the EF Core package, store plan grants as `PlanGrant` rows (`PlanGrant.For(planId, grant)`) and operator overrides
as `SubscriberOverride` rows, and read them back with `ToGrant()`.

## Resolving

```csharp
var planGrants = await context.Set<PlanGrant>().Where(g => g.PlanId == subscription.PlanId).ToListAsync(ct);
var overrides = await context.Set<SubscriberOverride>().Where(o => o.SubscriberId == subscriberId).ToListAsync(ct);

var set = subscription.AccessState == AccessState.Locked
    ? EntitlementSet.None
    : EntitlementResolver.Resolve(
        plan: planGrants.Select(g => g.ToGrant()),
        overrides: overrides.Select(o => o.ToGrant()),
        now: now,
        scales: price is null ? null : [PlanScale.For(PlanScale.SeatsKey, price, subscription.Quantity)],
        baseline: ["profile", "support"]);

if (!set.Allows("reports")) { return Results.Forbid(); }
```

- Features are the union of baseline, plan, add-ons and active overrides.
- The seat limit is the price's scale when it sets one (a volume step's quantity, a per-unit price's units), else the
  plan's seat grant, plus extra seats from add-ons and overrides. No seat grant anywhere means no limit (`null`).
- `EntitlementSet.All` allows everything (an internal or staff account); `EntitlementSet.None` allows nothing.
- Access is your call: the example gives nothing when Locked; you might keep read-only features.

## Caching

Resolving is cheap but needs several reads. Cache the set under a key that changes whenever it can change:

```csharp
var key = $"ent:{subscription.Id}:{subscription.EntitlementVersion}:{EntitlementResolver.OverrideVersion(grants, now)}";
var expires = EntitlementResolver.NextExpiry(grants, now);   // the next override to lapse; null if none
```

`EntitlementVersion` rises on every state, plan, seat and trial change. `OverrideVersion` rises when an override is added
or expires. Expire the cache entry at `NextExpiry`.

## Seat usage

`UsageLevels.Of(used, limit)` gives a `UsageLevel`: `Normal`, `Warning` (from 80% by default) or `Reached`. `UsageLevels.Rises(before,
after, limit)` is true when a change crosses into a higher level: the moment to send "you are using 4 of 5 seats".
Lowering seats below current use leaves the level at `Reached`; deciding who loses a seat is up to your app.

---

<!-- nav -->

- Previous: [Webhooks and provider sync](webhooks.md)
- [Documentation home](../README.md)
- Next: [Renewals and the sweep](renewals-and-sweep.md)
