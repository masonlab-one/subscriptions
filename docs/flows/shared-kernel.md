# Base entity types

_Step 5 of 18 in the [reading order](../README.md#reading-order)._

The engine's entities derive from the base types in
[MasonLab.SharedKernel](https://github.com/masonlab-one/shared-kernel), a small separate package. Build your own entities
on the same types and one set of infrastructure (audit, soft delete, domain events) covers yours and the engine's alike.

| Engine entity | Base type | Gives it |
| --- | --- | --- |
| `Plan`, `Subscription`, `Invoice` | `AggregateEntity` | Id, audit columns, soft delete, domain events |
| `Price`, `Payment` | `Entity` | Id, audit columns, soft delete |

```mermaid
classDiagram
    class IIdEntity {
        Guid Id
    }
    class IAuditableEntity {
        CreatedBy
        CreatedAt
        UpdatedBy
        UpdatedAt
        DeletedBy
        DeletedAt
        IsDeleted
    }
    class IHasDomainEvents {
        DomainEvents
        RaiseDomainEvent()
        ClearDomainEvents()
    }
    IIdEntity <|.. Entity
    IAuditableEntity <|.. Entity
    Entity <|-- AggregateEntity
    IHasDomainEvents <|.. AggregateEntity
    AggregateEntity <|-- Plan
    AggregateEntity <|-- Subscription
    AggregateEntity <|-- Invoice
    Entity <|-- Price
    Entity <|-- Payment
```

## Ids

A new entity gets a time-ordered version 7 `Guid` (`Guid.CreateVersion7()`), which keeps database indexes in insert
order. Constructors and factories take an optional id; `entity.WithId(id)` sets a given one and keeps the generated one
when it is null, which is handy in imports and tests.

## Audit columns

`CreatedBy`, `CreatedAt`, `UpdatedBy`, `UpdatedAt`, `DeletedBy`, `DeletedAt`. The engine never fills them: it does not
know who is acting. Fill them in one save interceptor for every `IAuditableEntity`:

```csharp
public sealed class AuditInterceptor(ICurrentUser user, TimeProvider time) : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        foreach (var entry in eventData.Context!.ChangeTracker.Entries<IAuditableEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedBy = user.Id;
                entry.Entity.CreatedAt = now;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedBy = user.Id;
                entry.Entity.UpdatedAt = now;
            }
        }

        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}
```

For background work (the sweep, webhooks) use a system actor such as `"billing-sweep"`. The EF Core mapping makes
`CreatedBy` required.

## Soft delete

`IsDeleted`, `DeletedBy` and `DeletedAt` are mapped, but no query filter is added: add
`HasQueryFilter(e => !e.IsDeleted)` if your app soft-deletes. Subscriptions and invoices are records you usually keep;
`Subscription.End()` locks a subscription without deleting it.

## Domain events

`Plan`, `Subscription` and `Invoice` can carry domain events (`RaiseDomainEvent`, `DomainEvents`,
`ClearDomainEvents`). The engine raises none itself today. Raise your own in your handlers (for example
`SubscriptionCancelled` after a successful `Cancel`) and dispatch them after the save the same way you do for your other
aggregates.

---

<!-- nav -->

- Previous: [EF Core storage](ef-core.md)
- [Documentation home](../README.md)
- Next: [Polar](polar.md)
