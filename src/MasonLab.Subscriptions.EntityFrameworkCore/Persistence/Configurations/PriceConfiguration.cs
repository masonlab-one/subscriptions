using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.SharedKernel.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;

/// <summary>Maps prices, their bands and provider ids as JSON.</summary>
internal sealed class PriceConfiguration(SubscriptionModelOptions options) : IEntityTypeConfiguration<Price>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Price> price)
    {
        price.ToTable(options.TablePrefix + "prices", options.Schema);
        price.HasKey(p => p.Id);
        price.Property(p => p.Id).ValueGeneratedNever();
        AuditColumns.Map(price);
        price.Property(p => p.Currency).HasMaxLength(3).IsRequired();
        price.Property(p => p.Interval).HasConversion<string>().HasMaxLength(ColumnLengths.Enum);
        price.Property(p => p.PricingModel).HasConversion<string>().HasMaxLength(ColumnLengths.Enum);
        price.Property(p => p.BandMode).HasConversion<string>().HasMaxLength(ColumnLengths.Enum);
        MoneyColumns.Money(price.Property(p => p.Amount), options);
        MoneyColumns.Money(price.Property(p => p.IntroAmount), options);
        MoneyColumns.Money(price.Property(p => p.UnitAmount), options);
        price.Ignore(p => p.ProviderPriceIds);
        price.Ignore(p => p.IntroProviderDiscountIds);
        price.Ignore(p => p.Bands);
        price.Property<Dictionary<string, string>>("_providerPriceIds").HasColumnName("ProviderPriceIds")
        .AsJson(options, () => new Dictionary<string, string>(StringComparer.Ordinal)).IsRequired();
        price.Property<Dictionary<string, string>>("_introProviderDiscountIds").HasColumnName("IntroProviderDiscountIds")
        .AsJson(options, () => new Dictionary<string, string>(StringComparer.Ordinal)).IsRequired();
        price.Property<List<PriceBand>>("_bands").HasColumnName("Bands").AsJson(options, () => []).IsRequired();

        // A price is never moved to another plan, and a plan with prices is retired, not deleted.
        price.HasOne<Plan>().WithMany().HasForeignKey(p => p.PlanId).OnDelete(DeleteBehavior.Restrict);
        price.HasIndex(p => new { p.PlanId, p.Currency, p.Interval });
    }
}
