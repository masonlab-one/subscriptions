using MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;

/// <summary>Maps operator overrides per subscriber.</summary>
internal sealed class SubscriberOverrideConfiguration(SubscriptionModelOptions options) : IEntityTypeConfiguration<SubscriberOverride>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SubscriberOverride> grant)
    {
        grant.ToTable(options.TablePrefix + "subscriber_overrides", options.Schema);
        grant.HasKey(g => g.Id);
        grant.Property(g => g.Id).ValueGeneratedNever();
        grant.Property(g => g.SubscriberId).HasMaxLength(ColumnLengths.Subscriber).IsRequired();
        grant.Property(g => g.Kind).HasConversion<string>().HasMaxLength(ColumnLengths.Enum);
        grant.Property(g => g.Key).HasMaxLength(ColumnLengths.Key);
        grant.Property(g => g.Reason).HasMaxLength(1024).IsRequired();
        grant.HasIndex(g => g.SubscriberId);
    }
}
