using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Data.Interceptors;

/// <summary>
/// Raises every changed subscription's and invoice's revision as it is saved, so two writers that loaded the same revision cannot both
/// save (the second gets a <see cref="DbUpdateConcurrencyException"/> and should reload and try again), and keeps its
/// provider key in step with its provider binding. Registered by
/// <see cref="SubscriptionDbContextOptionsExtensions.UseSubscriptions(DbContextOptionsBuilder)"/>.
/// </summary>
internal sealed class SubscriptionRevisionInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Raise(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Raise(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private static void Raise(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        // MySQL's provider sends a save of one batch (an update and an insert, say) without a transaction, so a failed
        // concurrency check would keep the rows written before it. Always wrap the save in one there.
        if (context.Database.AutoTransactionBehavior == AutoTransactionBehavior.WhenNeeded
            && context.Database.ProviderName?.StartsWith("MySql", StringComparison.OrdinalIgnoreCase) == true)
        {
            context.Database.AutoTransactionBehavior = AutoTransactionBehavior.Always;
        }

        foreach (var entry in context.ChangeTracker.Entries<Subscription>().Where(e => e.State is EntityState.Added or EntityState.Modified))
        {
            if (entry.Metadata.FindProperty(SubscriptionModelBuilderExtensions.ProviderKeyProperty) is not null)
            {
                var subscription = entry.Entity;
                entry.Property<string?>(SubscriptionModelBuilderExtensions.ProviderKeyProperty).CurrentValue =
                    subscription.ProviderSubscriptionId is { } id ? SubscriptionModelBuilderExtensions.ProviderKeyFor(subscription.Provider, id) : null;
            }

            // A model whose own concurrency token replaced the revision has no such property: that token does the work.
            if (entry.State == EntityState.Modified && entry.Metadata.FindProperty(SubscriptionModelBuilderExtensions.RevisionProperty) is not null)
            {
                var revision = entry.Property<long>(SubscriptionModelBuilderExtensions.RevisionProperty);
                revision.CurrentValue = revision.OriginalValue + 1;
            }
        }

        foreach (var entry in context.ChangeTracker.Entries<Invoice>().Where(e =>
            e.State == EntityState.Modified && e.Metadata.FindProperty(SubscriptionModelBuilderExtensions.RevisionProperty) is not null))
        {
            var revision = entry.Property<long>(SubscriptionModelBuilderExtensions.RevisionProperty);
            revision.CurrentValue = revision.OriginalValue + 1;
        }
    }
}
