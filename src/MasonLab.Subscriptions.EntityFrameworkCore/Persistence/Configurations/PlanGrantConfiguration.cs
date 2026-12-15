using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;

/// <summary>Maps what each plan grants.</summary>
internal sealed class PlanGrantConfiguration(SubscriptionModelOptions options) : IEntityTypeConfiguration<PlanGrant>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PlanGrant> grant)
    {
        grant.ToTable(options.TablePrefix + "plan_grants", options.Schema);
        grant.HasKey(g => g.Id);
        grant.Property(g => g.Id).ValueGeneratedNever();
        grant.Property(g => g.Kind).HasConversion<string>().HasMaxLength(ColumnLengths.Enum);
        grant.Property(g => g.Key).HasMaxLength(ColumnLengths.Key);
        grant.HasOne<Plan>().WithMany().HasForeignKey(g => g.PlanId).OnDelete(DeleteBehavior.Cascade);
    }
}
