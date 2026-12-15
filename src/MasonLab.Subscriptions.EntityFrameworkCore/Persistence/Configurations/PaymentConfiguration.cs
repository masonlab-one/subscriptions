using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Constants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;

/// <summary>Maps payments, one per provider receipt.</summary>
internal sealed class PaymentConfiguration(SubscriptionModelOptions options) : IEntityTypeConfiguration<Payment>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Payment> payment)
    {
        payment.ToTable(options.TablePrefix + "payments", options.Schema);
        payment.HasKey(p => p.Id);
        payment.Property(p => p.Id).ValueGeneratedNever();
        AuditColumns.Map(payment);
        payment.Property(p => p.SubscriberId).HasMaxLength(ColumnLengths.Subscriber).IsRequired();
        payment.Property(p => p.Provider).HasMaxLength(PaymentProviders.MaxNameLength).IsRequired();
        payment.Property(p => p.Method).HasMaxLength(ColumnLengths.Key).IsRequired();
        payment.Property(p => p.Currency).HasMaxLength(3).IsRequired();
        payment.Property(p => p.Reference).HasMaxLength(Payment.MaxReferenceLength).IsRequired();
        payment.Property(p => p.NormalizedReference).HasMaxLength(Payment.MaxReferenceLength).IsRequired();
        payment.Property(p => p.Status).HasConversion<string>().HasMaxLength(ColumnLengths.Enum);
        MoneyColumns.Money(payment.Property(p => p.Amount), options);
        MoneyColumns.Money(payment.Property(p => p.WithheldAmount), options);

        // One receipt is recorded once per provider, however it was typed.
        payment.HasIndex(p => new { p.Provider, p.NormalizedReference }).IsUnique();
        payment.HasOne<Invoice>().WithMany().HasForeignKey(p => p.InvoiceId).OnDelete(DeleteBehavior.Restrict);
    }
}
