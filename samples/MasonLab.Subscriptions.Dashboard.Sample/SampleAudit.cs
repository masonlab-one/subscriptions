using MasonLab.SharedKernel.Entities.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

/// <summary>Fills the audit columns, as an app's own save interceptor would.</summary>
internal sealed class SampleAudit(TimeProvider time) : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        foreach (var entry in eventData.Context!.ChangeTracker.Entries<IAuditableEntity>().Where(e => e.State == EntityState.Added))
        {
            (entry.Entity.CreatedBy, entry.Entity.CreatedAt) = ("sample", now);
        }

        return ValueTask.FromResult(result);
    }
}
