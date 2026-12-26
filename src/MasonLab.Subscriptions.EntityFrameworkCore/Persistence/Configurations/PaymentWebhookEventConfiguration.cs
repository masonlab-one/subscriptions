using MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Constants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;

/// <summary>Maps the webhook inbox, unique per provider event.</summary>
internal sealed class PaymentWebhookEventConfiguration(SubscriptionModelOptions options) : IEntityTypeConfiguration<PaymentWebhookEvent>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PaymentWebhookEvent> webhook)
    {
        webhook.ToTable(options.TablePrefix + "payment_webhook_events", options.Schema);
        webhook.HasKey(w => w.Id);
        webhook.Property(w => w.Id).ValueGeneratedNever();
        webhook.Property(w => w.Provider).HasMaxLength(PaymentProviders.MaxNameLength).IsRequired();
        webhook.Property(w => w.ProviderEventId).HasMaxLength(ColumnLengths.ProviderId).IsRequired();
        webhook.Property(w => w.EventType).HasMaxLength(ColumnLengths.ProviderId).IsRequired();
        webhook.Property(w => w.Error).HasMaxLength(2048);
        webhook.Property(w => w.Outcome).HasConversion<string>().HasMaxLength(ColumnLengths.Enum);
        var payload = webhook.Property(w => w.Payload).IsRequired();
        if (options.JsonColumnType is { } type)
        {
            payload.HasColumnType(type);
        }

        // A redelivered event fails this index, which is how a duplicate is recognised.
        webhook.HasIndex(w => new { w.Provider, w.ProviderEventId }).IsUnique();
        webhook.HasIndex(w => new { w.ProcessedAt, w.ReceivedAt });
        webhook.HasIndex(w => new { w.Outcome, w.NextAttemptAt });
    }
}
