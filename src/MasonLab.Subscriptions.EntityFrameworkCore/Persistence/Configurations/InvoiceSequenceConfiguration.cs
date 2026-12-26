using MasonLab.Subscriptions.Application.Invoices.Services;
using MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;

internal sealed class InvoiceSequenceConfiguration(SubscriptionModelOptions options) : IEntityTypeConfiguration<InvoiceSequence>
{
    public void Configure(EntityTypeBuilder<InvoiceSequence> sequence)
    {
        sequence.ToTable(options.TablePrefix + "invoice_sequences", options.Schema);
        sequence.HasKey(s => s.Prefix);
        sequence.Property(s => s.Prefix).HasMaxLength(InvoiceNumber.MaxPrefixLength).ValueGeneratedNever();

        // Two saves that drew the same number: the second fails and is tried again.
        sequence.Property(s => s.Next).IsConcurrencyToken();
    }
}
