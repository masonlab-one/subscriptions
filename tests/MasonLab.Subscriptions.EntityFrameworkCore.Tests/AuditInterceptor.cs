using MasonLab.SharedKernel.Entities.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Tests;

/// <summary>Fills the audit columns as an app's own save interceptor would.</summary>
internal sealed class AuditInterceptor(TimeProvider time) : SaveChangesInterceptor
{
    public const string Actor = "billing-tests";

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Stamp(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Stamp(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Stamp(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var now = time.GetUtcNow().UtcDateTime;
        foreach (var entry in context.ChangeTracker.Entries<IAuditableEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                (entry.Entity.CreatedBy, entry.Entity.CreatedAt) = (Actor, now);
            }
            else if (entry.State == EntityState.Modified)
            {
                (entry.Entity.UpdatedBy, entry.Entity.UpdatedAt) = (Actor, now);
            }
        }
    }
}
