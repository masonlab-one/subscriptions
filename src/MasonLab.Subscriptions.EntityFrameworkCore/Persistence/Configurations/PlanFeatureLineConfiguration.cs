using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;

/// <summary>Maps the lines of each plan's pricing card, one position per line.</summary>
internal sealed class PlanFeatureLineConfiguration(SubscriptionModelOptions options) : IEntityTypeConfiguration<PlanFeatureLine>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PlanFeatureLine> line)
    {
        line.ToTable(options.TablePrefix + "plan_feature_lines", options.Schema);
        line.HasKey(l => l.Id);
        line.Property(l => l.Id).ValueGeneratedNever();
        line.Property(l => l.Kind).HasConversion<string>().HasMaxLength(ColumnLengths.Enum);
        line.Property(l => l.Text).HasMaxLength(PlanFeatureLine.MaxTextLength).IsRequired();
        line.Property(l => l.Tooltip).HasMaxLength(PlanFeatureLine.MaxTooltipLength);
        line.Property(l => l.EntitlementKey).HasMaxLength(PlanFeatureLine.MaxEntitlementKeyLength);
        line.HasIndex(l => new { l.PlanId, l.Position }).IsUnique();
        line.HasOne<Plan>().WithMany().HasForeignKey(l => l.PlanId).OnDelete(DeleteBehavior.Cascade);
    }
}
