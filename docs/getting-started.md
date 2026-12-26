# Getting started

_Step 1 of 20 in the [reading order](README.md#reading-order)._

This guide builds billing into one ASP.NET Core app from nothing to a paying subscriber, in the order you would do it.
Each step does the minimum and links to the page with the details. The example app sells a "Pro" plan monthly through
Polar, stores everything in PostgreSQL, and bills a few customers by bank transfer.

## The journey

```mermaid
flowchart LR
    s1[1 Install] --> s2[2 Storage] --> s3[3 Provider] --> s4[4 Plans and prices]
    s4 --> s5[5 Checkout] --> s6[6 Webhooks] --> s7[7 Entitlements]
    s7 --> s8[8 Sweep job] --> s9[9 Changes and cancel] --> s10[10 Manual billing] --> s11[11 Go live]
```

Read [Concepts](flows/concepts.md) first if you have five
minutes: it explains the one idea everything rests on. The engine decides; your app loads, calls and saves.

## Requirements

- .NET 10 or .NET 11. EF Core follows your target framework: EF Core 10 on .NET 10, EF Core 11 on .NET 11.
- A database with an EF Core provider: PostgreSQL, SQL Server, SQLite, MySQL or Oracle. MySQL and Oracle need .NET 10,
  because their providers have no EF Core 11 release yet.
- For online payments, a [Polar](https://polar.sh) organization and an access token. Its sandbox works for development.
  Manual billing (bank transfer, cash, cheque) needs no account.
- A place to run a background job every few minutes, for renewals and reminders
  ([Renewals and the sweep](flows/renewals-and-sweep.md)).

## 1. Install

```sh
dotnet add package MasonLab.Subscriptions.EntityFrameworkCore   # brings MasonLab.Subscriptions
dotnet add package MasonLab.Subscriptions.Polar
dotnet add package Npgsql.EntityFrameworkCore.PostgreSQL   # or your database's EF Core provider (step 2)
```

## 2. Storage

Map the subscription model into your own `DbContext`, fill the audit columns, and add a migration.

```csharp
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplySubscriptionModel(o => { o.Schema = "billing"; o.JsonColumnType = "jsonb"; });
}

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<AuditInterceptor>();
builder.Services.AddDbContextFactory<AppDbContext>((sp, o) => o
    .UseNpgsql(builder.Configuration.GetConnectionString("App"))
    .UseSubscriptions()
    .AddInterceptors(sp.GetRequiredService<AuditInterceptor>()));
```

```sh
dotnet ef migrations add Billing && dotnet ef database update
```

The example uses PostgreSQL. For another database, change the package, the `Use...` call and the model options:

| Database | Package | Register with | Model options |
| --- | --- | --- | --- |
| PostgreSQL | `Npgsql.EntityFrameworkCore.PostgreSQL` | `.UseNpgsql(cs)` | `Schema = "billing"`, `JsonColumnType = "jsonb"` |
| SQL Server | `Microsoft.EntityFrameworkCore.SqlServer` | `.UseSqlServer(cs)` | `Schema = "billing"` |
| SQLite | `Microsoft.EntityFrameworkCore.Sqlite` | `.UseSqlite(cs)` | `TablePrefix = "billing_"` |
| MySQL (.NET 10) | `MySql.EntityFrameworkCore` | `.UseMySQL(cs)` | `TablePrefix = "billing_"` |
| Oracle (.NET 10) | `Oracle.EntityFrameworkCore` | `.UseOracle(cs)` | `TablePrefix = "billing_"` |

Full code and connection strings for each: [EF Core storage](flows/ef-core.md#setup).

`AuditInterceptor` is yours: it sets `CreatedBy` and `UpdatedBy`
([example](flows/shared-kernel.md)).

## 3. Payment provider

```csharp
builder.Services.AddOptions<PolarOptions>().BindConfiguration("Polar");
builder.Services.AddPolarPayments();
builder.Services.AddSingleton<IPaymentProvider, ManualPaymentProvider>();
builder.Services.AddSingleton(sp => new PaymentProviderRegistry(sp.GetServices<IPaymentProvider>()));
```

Put `AccessToken` and `WebhookSecret` in your secret store and start with `"Sandbox": true`. In Polar's dashboard,
create a product for each plan and interval, and a webhook endpoint pointing at step 6's route. More:
[Polar](flows/polar.md).

## 4. Plans and prices

Seed them once (a migration's data step, an admin screen or a startup seeder):

```csharp
var pro = new Plan("Pro") { TrialDays = 14, GraceDays = 7, MoneyBackDays = 14 };
var monthly = Price.Create(pro.Id, "USD", BillingInterval.Monthly, 29m).Value!;
monthly.SetProviderPriceIds(new Dictionary<string, string> { [PolarOptions.ProviderName] = "prod_…" });

context.AddRange(pro, monthly,
    PlanGrant.For(pro.Id, EntitlementGrant.Feature("reports")),
    PlanGrant.For(pro.Id, EntitlementGrant.Seats(5)));
await context.SaveChangesAsync();
```

This is a flat monthly price. Yearly prices, per-seat prices with bands, volume steps, one-off prices, quotes and
introductory offers are in [Plans and prices](flows/plans-and-prices.md). A price never changes once sold: a new amount
is a new price, and the old one is archived.

## 5. Checkout

An endpoint creates the subscription (with its trial) and sends the subscriber to Polar:

```csharp
app.MapPost("/billing/checkout", async (Guid priceId, AppDbContext db, PaymentProviderRegistry registry,
    ICurrentUser user, TimeProvider time, CancellationToken ct) =>
{
    var now = time.GetUtcNow().UtcDateTime;
    var price = await db.Set<Price>().SingleAsync(p => p.Id == priceId, ct);
    var plan = await db.Set<Plan>().SingleAsync(p => p.Id == price.PlanId, ct);

    var subscription = new Subscription(user.OrganizationId, plan.Id, price.Id);
    if (plan.TrialDays > 0) { subscription.StartTrial(now, now.AddDays(plan.TrialDays)); }
    db.Add(subscription);
    await db.SaveChangesAsync(ct);

    var checkout = registry.ResolveCheckout(subscription).Value!;
    var session = await checkout.CreateCheckoutAsync(new PaymentCheckoutRequest(
        user.OrganizationId, subscription.Id, price.Id, price.ProviderPriceIds[checkout.Name], price.Currency,
        user.Name, user.Email, new Uri("https://app.example.com/billing/done")), ct);

    return session.IsSuccess ? Results.Ok(session.Value!.Url) : Results.Problem(session.Error!.Message);
});
```

More: [Checkout](flows/checkout.md) and
[Trials](flows/trials.md).

## 6. Webhooks

Two parts: an endpoint that verifies and stores each delivery once, and a worker that applies stored events to your
subscriptions (bind on first sight, apply the provider's state, record payments). This is the step that turns the
checkout into an Active subscription. Copy both from
[Webhooks and provider sync](flows/webhooks.md); it walks the
whole path in order.

## 7. Entitlements

Gate features and seats on what the subscriber's plan grants:

```csharp
var set = EntitlementResolver.Resolve(planGrants.Select(g => g.ToGrant()), overrides.Select(o => o.ToGrant()), now);
if (subscription.AccessState == AccessState.Locked || !set.Allows("reports")) { return Results.Forbid(); }
```

Cache it under `EntitlementVersion`. More:
[Entitlements](flows/entitlements.md).

## 8. The sweep job

A background job, every minute, runs what time makes due: trial ends, grace ends, cancellations taking effect,
overdue invoices, reminders, manual renewals. Copy the job from
[Renewals and the sweep](flows/renewals-and-sweep.md) into a
`BackgroundService` (or your scheduler). Without it, nothing ever locks.

## 9. Plan changes and cancellation

Endpoints for the subscriber's own billing page: change plan or seats
([Plan changes](flows/plan-changes.md)), cancel and undo
([Cancellation](flows/cancellation.md)), and a link to Polar's
portal for cards and receipts. Change your side with the engine, then tell Polar.

## 10. Manual billing (optional)

For customers who pay by bank transfer: issue the first invoice instead of a checkout, and give an operator a screen to
record payments. The sweep from step 8 already renews and chases them. More:
[Manual billing](flows/manual-billing.md) and
[Refunds and disputes](flows/refunds-and-disputes.md).

## 11. Go live

- [ ] Webhook endpoint reachable over HTTPS, signature checked, every event type from step 3 subscribed.
- [ ] Inbox worker and sweep job running on every environment, with logs for refused transitions.
- [ ] A reconciliation job (daily is enough) in `ProviderSyncMode.Reconciliation`, with `Drift` sent to an operator.
- [ ] Audit columns filled, and backups of the billing schema.
- [ ] One full run in Polar's sandbox: checkout, renewal, failed payment, cancel, refund.
- [ ] `Sandbox` set to `false` and production keys in the secret store.

## Where to go next

Read the flow pages in order from [Concepts](flows/concepts.md), or jump to the one you need from the
[reading order](README.md#reading-order). Adding a provider other than Polar: [Writing a payment provider](flows/providers.md).

---

<!-- nav -->

- [Documentation home](README.md)
- Next: [Concepts](flows/concepts.md)
