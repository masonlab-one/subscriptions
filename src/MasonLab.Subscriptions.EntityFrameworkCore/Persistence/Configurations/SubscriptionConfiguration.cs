using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;

/// <summary>Maps subscriptions with the revision, claim and provider-key shadow columns.</summary>
internal sealed class SubscriptionConfiguration(SubscriptionModelOptions options) : IEntityTypeConfiguration<Subscription>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Subscription> subscription)
    {
        subscription.ToTable(options.TablePrefix + "subscriptions", options.Schema);
        subscription.HasKey(s => s.Id);
        subscription.Property(s => s.Id).ValueGeneratedNever();
        AuditColumns.Map(subscription);
        subscription.Property(s => s.SubscriberId).HasMaxLength(ColumnLengths.Subscriber).IsRequired();
        subscription.Property(s => s.Provider).HasMaxLength(PaymentProviders.MaxNameLength).IsRequired();
        subscription.Property(s => s.State).HasConversion<string>().HasMaxLength(ColumnLengths.Enum);
        subscription.Property(s => s.ProviderStatus).HasConversion<string>().HasMaxLength(ColumnLengths.Enum);
        subscription.Property(s => s.AccessState).HasConversion<string>().HasMaxLength(ColumnLengths.Enum);
        subscription.Property(s => s.CancellationReason).HasConversion<string>().HasMaxLength(ColumnLengths.Enum);
        subscription.Property(s => s.CancellationNote).HasMaxLength(500);
        subscription.Property(s => s.ProviderSubscriptionId).HasMaxLength(Subscription.MaxProviderIdLength);
        subscription.Property(s => s.ProviderCustomerId).HasMaxLength(Subscription.MaxProviderIdLength);
        MoneyColumns.Money(subscription.Property(s => s.IntroAmount), options);
        subscription.Property(s => s.IntroInterval).HasConversion<string>().HasMaxLength(ColumnLengths.Enum);
        subscription.Property(s => s.IntroCurrency).HasMaxLength(3);
        subscription.Ignore(s => s.PlansHeld);
        subscription.Property<List<Guid>>("_plansHeld").HasColumnName("PlansHeld").AsJson(options, () => []).IsRequired();

        // Dropped at model finalization when the app maps its own token (see SubscriptionConventions).
        subscription.Property<long>(SubscriptionModelBuilderExtensions.RevisionProperty).IsConcurrencyToken();
        subscription.Property<DateTime?>(SubscriptionModelBuilderExtensions.ClaimedUntilProperty);

        subscription.HasIndex(s => s.SubscriberId);
        subscription.HasIndex(s => s.RenewalAt);
        // One provider subscription binds one subscription. A composite unique index over a nullable column treats NULLs
        // differently per database (Oracle refuses a second ('Manual', NULL)), so the pair is kept in one nullable column,
        // set on save, which every database indexes alike. It holds a hash: a full id is too long for an index key on SQL
        // Server and MySQL.
        subscription.Property<string?>(SubscriptionModelBuilderExtensions.ProviderKeyProperty)
            .HasMaxLength(SubscriptionModelBuilderExtensions.ProviderKeyLength).IsUnicode(false);
        subscription.HasIndex(SubscriptionModelBuilderExtensions.ProviderKeyProperty).IsUnique();
        subscription.HasOne<Plan>().WithMany().HasForeignKey(s => s.PlanId).OnDelete(DeleteBehavior.Restrict);
        subscription.HasOne<Price>().WithMany().HasForeignKey(s => s.PriceId).OnDelete(DeleteBehavior.Restrict);
        subscription.HasOne<Price>().WithMany().HasForeignKey(s => s.PendingPriceId).OnDelete(DeleteBehavior.Restrict);
        subscription.HasOne<Price>().WithMany().HasForeignKey(s => s.IntroPriceId).OnDelete(DeleteBehavior.Restrict);
    }
}
