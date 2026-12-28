# EF Core storage

_Step 4 of 21 in the [reading order](../README.md#reading-order)._

`MasonLab.Subscriptions.EntityFrameworkCore` maps every entity onto your own `DbContext`, so subscriptions live in your
database, your migrations and your transactions. It adds optimistic concurrency, sweep claims and a webhook inbox. Everything
goes through EF Core, with no hand-written SQL, and it is tested on PostgreSQL, SQL Server, MySQL, Oracle and SQLite.

## Setup

Map the model in your `DbContext` once; the code is the same on every database. Only the options and the `Use...` call
change.

```csharp
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplySubscriptionModel(o =>
        {
            o.Schema = "billing";          // optional; null for the database's default
            o.TablePrefix = "sub_";        // optional; null for none
            o.JsonColumnType = "jsonb";    // PostgreSQL only; leave null elsewhere (text)
        });
    }
}
```

Then register the context with your database's provider (below), add `UseSubscriptions()` and your audit interceptor,
and run `dotnet ef migrations add Subscriptions` as usual. `MoneyPrecision` and `MoneyScale` (18, 4) set the decimal
columns.

| Database | EF Core provider | Tested on | Notes |
| --- | --- | --- | --- |
| PostgreSQL | `Npgsql.EntityFrameworkCore.PostgreSQL` | .NET 10, 11 | `JsonColumnType = "jsonb"`; xmin token |
| SQL Server | `Microsoft.EntityFrameworkCore.SqlServer` | .NET 10, 11 | rowversion token; temporal tables |
| SQLite | `Microsoft.EntityFrameworkCore.Sqlite` | .NET 10, 11 | Good for tests |
| MySQL | `MySql.EntityFrameworkCore` | .NET 10 | No EF Core 11 provider yet |
| Oracle | `Oracle.EntityFrameworkCore` | .NET 10 | No EF Core 11 provider yet; fill `CreatedBy` |

### PostgreSQL

```sh
dotnet add package Npgsql.EntityFrameworkCore.PostgreSQL
```

```csharp
modelBuilder.ApplySubscriptionModel(o =>
{
    o.Schema = "billing";
    o.JsonColumnType = "jsonb";
});

services.AddDbContextFactory<AppDbContext>((sp, o) => o
    .UseNpgsql(configuration.GetConnectionString("App"))   // Host=...;Database=app;Username=...;Password=...
    .UseSubscriptions()
    .AddInterceptors(sp.GetRequiredService<AuditInterceptor>()));
```

`jsonb` lets you index and query the JSON columns. For PostgreSQL's own `xmin` token instead of `Revision`, see
[Concurrency](#concurrency).

### SQL Server

```sh
dotnet add package Microsoft.EntityFrameworkCore.SqlServer
```

```csharp
modelBuilder.ApplySubscriptionModel(o => o.Schema = "billing");   // JSON stays nvarchar(max)

services.AddDbContextFactory<AppDbContext>((sp, o) => o
    .UseSqlServer(configuration.GetConnectionString("App"))   // Server=...;Database=app;...;TrustServerCertificate=true
    .UseSubscriptions()
    .AddInterceptors(sp.GetRequiredService<AuditInterceptor>()));
```

Use `rowversion` instead of `Revision` if you like ([Concurrency](#concurrency)), and
[temporal tables](#history-with-temporal-tables-sql-server) for history.

### SQLite

```sh
dotnet add package Microsoft.EntityFrameworkCore.Sqlite
```

```csharp
modelBuilder.ApplySubscriptionModel(o => o.TablePrefix = "billing_");   // SQLite has no schemas: leave Schema null

services.AddDbContextFactory<AppDbContext>((sp, o) => o
    .UseSqlite(configuration.GetConnectionString("App"))   // Data Source=app.db
    .UseSubscriptions()
    .AddInterceptors(sp.GetRequiredService<AuditInterceptor>()));
```

Good for tests and single-instance apps. For an in-memory database, open one `SqliteConnection("Data Source=:memory:")`,
keep it open for the test's lifetime and pass it to `UseSqlite(connection)`: the database lives only as long as that
connection.

### MySQL

```sh
dotnet add package MySql.EntityFrameworkCore
```

```csharp
modelBuilder.ApplySubscriptionModel(o => o.TablePrefix = "billing_");   // a MySQL schema is a database: leave Schema null

services.AddDbContextFactory<AppDbContext>((sp, o) => o
    .UseMySQL(configuration.GetConnectionString("App"))   // Server=...;Database=app;Uid=...;Pwd=...
    .UseSubscriptions()
    .AddInterceptors(sp.GetRequiredService<AuditInterceptor>()));
```

Tested with Oracle's `MySql.EntityFrameworkCore` (note `UseMySQL`, upper case), on .NET 10 only: it has no EF Core 11
release yet. Pomelo's provider is not tested.

That provider sends a save made of one batch without a transaction, so a failed concurrency check would keep the rows
written before it in the same save. `UseSubscriptions()` sets `AutoTransactionBehavior.Always` on a MySQL context whose
setting is still the default, so every save is all or nothing.

### Oracle

```sh
dotnet add package Oracle.EntityFrameworkCore
```

```csharp
modelBuilder.ApplySubscriptionModel(o => o.TablePrefix = "billing_");   // the user is the schema: leave Schema null

services.AddDbContextFactory<AppDbContext>((sp, o) => o
    .UseOracle(configuration.GetConnectionString("App"))   // User Id=app;Password=...;Data Source=host:1521/FREEPDB1
    .UseSubscriptions()
    .AddInterceptors(sp.GetRequiredService<AuditInterceptor>()));
```

In Oracle a user is a schema, so the tables go into the connecting user's schema; a `TablePrefix` keeps several apps
apart in one schema. Set `Schema` only to write into another user's schema that you have rights on. Oracle stores an
empty string as NULL, so `CreatedBy` must be filled by your interceptor ([Audit](#audit-and-soft-delete)). Tested on
.NET 10 only.

## API at a glance

| Class | Members |
| --- | --- |
| `SubscriptionModelBuilderExtensions` | `modelBuilder.ApplySubscriptionModel(options)` |
| `SubscriptionModelOptions` | `Schema`, `TablePrefix`, `JsonColumnType`, `MoneyPrecision`, `MoneyScale`, `ColumnNaming`, `SubscriberFilter` |
| `SubscriptionDbContextOptionsExtensions` | `optionsBuilder.UseSubscriptions()`: the revision interceptor and the own-token convention |
| `SubscriptionSweepClaims` | `context.ClaimDueAsync(now, lease, take, ct)`, `context.ReleaseClaim(subscription)` |
| `PaymentWebhookInbox` | `contexts.ReceiveAsync(provider, envelope, receivedAt)` on your `IDbContextFactory` |
| `InvoiceSequences` | `context.AssignInvoiceNumberAsync(invoice, prefix, ct)`: the next number, drawn in the same save |

## Tables

| Table | Entity | Notable indexes |
| --- | --- | --- |
| `plans` | `Plan` | |
| `prices` | `Price` | plan + currency + interval |
| `plan_grants` | `PlanGrant` | |
| `plan_feature_lines` | `PlanFeatureLine` | unique plan + position |
| `subscriptions` | `Subscription` | subscriber; `RenewalAt` (sweeps); unique provider key |
| `invoices` | `Invoice` | unique `Number`; subscriber + issued; subscription + status |
| `payments` | `Payment` | unique provider + normalized reference |
| `subscriber_overrides` | `SubscriberOverride` | subscriber |
| `payment_webhook_events` | `PaymentWebhookEvent` | unique provider + event id; processed + received; outcome + next attempt |
| `invoice_sequences` | `InvoiceSequence` | key prefix |

Lists and maps (provider price ids, bands, invoice lines, plans held) are JSON columns. Shadow columns you do not see on
the entities: `Revision` (concurrency), `ProviderKey` (a SHA-256 hash of `provider:subscriptionId`,
unique once bound) and `ClaimedUntil`
(sweep leases).

Provider ids can be as long as an app store's purchase token (`Subscription.MaxProviderIdLength`, 1,100 characters),
too long for a unique index on SQL Server or MySQL, so `ProviderKey` holds a 64-character hash
(`SubscriptionModelBuilderExtensions.ProviderKeyFor`). Find a bound subscription with
`context.Set<Subscription>().FindBoundToAsync(provider, providerSubscriptionId)`: it uses the key, and falls back to the
full id for a row whose key is still the plain `provider:id` of 0.2 (`WhereBoundTo` is the key-only query). Coming from
0.2, add a migration (wider id columns, shorter key) and run `context.RefreshProviderKeysAsync()` once so lookups use
the index; until then the fallback finds those rows, and saving one rewrites its key. It is safe to run again. Coming
from 0.4, add a migration: the provider customer and subscription id columns widen from 1,024 to 1,100 characters.
Nothing else changes, and the key and its index stay as they are. Coming from 0.5, add a migration: invoices gain a
`Revision` column (see [Concurrency](#concurrency)), and subscriptions gain `IntroInterval` and `IntroCurrency`, both
nullable. Existing rows need no data change: introductory terms granted before then follow only their own price.

## Column names

Columns are named after the properties (`SubscriberId`). Set `ColumnNaming.SnakeCase` for `subscriber_id`, the usual
style on PostgreSQL:

```csharp
modelBuilder.ApplySubscriptionModel(new SubscriptionModelOptions { ColumnNaming = ColumnNaming.SnakeCase });
```

Choose it before the first migration: switching later renames every column.

## Scoping to one subscriber

When one database holds many subscribers (organizations, workspaces, users), set `SubscriberFilter` to a condition on
the subscriber id. It becomes a named query filter on subscriptions, invoices, payments and subscriber overrides, so a
query in a request only sees the current subscriber's rows:

```csharp
public sealed class BillingContext(DbContextOptions<BillingContext> options) : DbContext(options)
{
    public string? CurrentSubscriberId { get; set; }   // set per request

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplySubscriptionModel(new SubscriptionModelOptions
        {
            SubscriberFilter = subscriberId => CurrentSubscriberId == null || subscriberId == CurrentSubscriberId,
        });
}
```

Refer to a member of your context in the condition (as above), so EF Core reads its value on every query. Admin screens
and background jobs turn the filter off by name:
`context.Set<Invoice>().IgnoreQueryFilters([SubscriptionModelBuilderExtensions.SubscriberFilterName])`.
`ClaimDueAsync` already does, so the sweep sees every subscriber. Plans, prices and the webhook inbox are not filtered.

## Concurrency

Two writers loading the same subscription cannot both save: every save bumps `Revision`, and the second gets
`DbUpdateConcurrencyException`. Reload and retry.

Invoices carry the same `Revision`, so two payments that race for one open invoice cannot both mark it paid: the
second save fails, its payment row with it.

Prefer your database's own token? Map it after `ApplySubscriptionModel`, and `UseSubscriptions()` notices and drops the
portable revision:

```csharp
// PostgreSQL: xmin
modelBuilder.Entity<Subscription>().Property<uint>("Version").IsRowVersion();

// SQL Server: rowversion
modelBuilder.Entity<Subscription>().Property<byte[]>("RowVersion").IsRowVersion();
```

Do the same for `Invoice` if you like; each entity drops its own revision only when it has a token of its own.

## Sweep claims

```csharp
var due = await context.ClaimDueAsync(now, lease: TimeSpan.FromMinutes(5), take: 100, ct);
// ... apply, ScheduleReview, then for each:
context.ReleaseClaim(subscription);
await context.SaveChangesAsync(ct);
```

`ClaimDueAsync` picks subscriptions with `RenewalAt <= now` and no live claim, claims them in one `ExecuteUpdate` that
rechecks the condition, and returns only the rows this worker won. Several app instances can sweep at once; a crashed
worker's claim lapses with its lease. Make the lease longer than one batch takes. See
[Renewals and the sweep](renewals-and-sweep.md).

## Webhook inbox

`contexts.ReceiveAsync(provider, envelope, receivedAt)` stores a verified delivery on a context of its own (it never
saves your pending changes) and returns null for a redelivery. Each row also carries `Outcome` (`Pending`, `Applied`,
`Ignored`, `Unmatched` or `Failed`), `ClaimedUntil` (a worker's lease) and `NextAttemptAt` (when a retry is due), which
the [Hosting](hosting.md) package uses. See [Webhooks](webhooks.md).

## Invoice numbers

`context.AssignInvoiceNumberAsync(invoice, "INV-", ct)` gives the invoice the next number for the prefix from the
`invoice_sequences` table and moves the counter on, both in the context: save them together. The counter is a
concurrency token, so when two saves draw the same number the second throws `DbUpdateConcurrencyException` (or
`DbUpdateException` the first time a prefix is used) and you run the unit of work again. When you move from your own
counter, insert a row with `Next` after your highest number.

## Audit and soft delete

The entities carry audit columns and `IsDeleted` from
[MasonLab.SharedKernel](shared-kernel.md). They are mapped
but not filled: set `CreatedBy` and `UpdatedBy` in your own save interceptor. `CreatedBy` is required (up to 256
characters), and Oracle stores an empty string as NULL, so there an unfilled `CreatedBy` fails the save. No soft-delete
query filter is added; add `HasQueryFilter(e => !e.IsDeleted)` yourself if you use it.

## History with temporal tables (SQL Server)

```csharp
modelBuilder.Entity<Subscription>().ToTable(t => t.IsTemporal(h =>
{
    h.HasPeriodStart("ValidFrom");
    h.HasPeriodEnd("ValidTo");
}));
```

Name the period columns: EF Core's defaults (`PeriodStart`, `PeriodEnd`) clash with the subscription's own.

---

<!-- nav -->

- Previous: [Subscription lifecycle](lifecycle.md)
- [Documentation home](../README.md)
- Next: [Base entity types](shared-kernel.md)
