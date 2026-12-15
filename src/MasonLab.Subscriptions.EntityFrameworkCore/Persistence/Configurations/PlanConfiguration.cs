using MasonLab.Subscriptions.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;

/// <summary>Maps plans and their names.</summary>
internal sealed class PlanConfiguration(SubscriptionModelOptions options) : IEntityTypeConfiguration<Plan>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Plan> plan)
    {
        plan.ToTable(options.TablePrefix + "plans", options.Schema);
        plan.HasKey(p => p.Id);
        plan.Property(p => p.Id).ValueGeneratedNever();
        AuditColumns.Map(plan);
        plan.Property(p => p.Name).HasMaxLength(Plan.MaxNameLength).IsRequired();
    }
}
