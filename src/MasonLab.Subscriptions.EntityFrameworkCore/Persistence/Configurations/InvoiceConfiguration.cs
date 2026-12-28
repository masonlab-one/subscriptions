using MasonLab.Subscriptions.Application.Invoices.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;

/// <summary>Maps invoices, their lines as JSON and the unique number.</summary>
internal sealed class InvoiceConfiguration(SubscriptionModelOptions options) : IEntityTypeConfiguration<Invoice>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Invoice> invoice)
    {
        invoice.ToTable(options.TablePrefix + "invoices", options.Schema);
        invoice.HasKey(i => i.Id);
        invoice.Property(i => i.Id).ValueGeneratedNever();
        AuditColumns.Map(invoice);
        invoice.Property(i => i.SubscriberId).HasMaxLength(ColumnLengths.Subscriber).IsRequired();
        invoice.Property(i => i.Number).HasMaxLength(InvoiceNumber.MaxPrefixLength + 20);
        invoice.Property(i => i.Status).HasConversion<string>().HasMaxLength(ColumnLengths.Enum);
        invoice.Property(i => i.Currency).HasMaxLength(3).IsRequired();
        MoneyColumns.Money(invoice.Property(i => i.Total), options);
        invoice.Ignore(i => i.Lines);
        invoice.Property<List<InvoiceLine>>("_lines").HasColumnName("Lines").AsJson(options, () => []).IsRequired();

        // Two payments racing for one open invoice: the second save fails. Dropped when the app maps its own token.
        invoice.Property<long>(SubscriptionModelBuilderExtensions.RevisionProperty).IsConcurrencyToken();

        invoice.HasIndex(i => i.Number).IsUnique();
        invoice.HasIndex(i => new { i.SubscriberId, i.IssuedAt });
        invoice.HasIndex(i => new { i.SubscriptionId, i.Status });
        invoice.HasOne<Subscription>().WithMany().HasForeignKey(i => i.SubscriptionId).OnDelete(DeleteBehavior.Restrict);
    }
}
