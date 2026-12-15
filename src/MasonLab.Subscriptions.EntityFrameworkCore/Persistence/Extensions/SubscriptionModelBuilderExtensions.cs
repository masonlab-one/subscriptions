using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;

/// <summary>Maps the subscription engine's types onto your own <see cref="DbContext"/>.</summary>
public static class SubscriptionModelBuilderExtensions
{
    /// <summary>
    /// The portable shadow concurrency token on subscriptions, raised on every save. Dropped automatically when you map
    /// your database's own token on <see cref="Subscription"/> (PostgreSQL <c>xmin</c>, SQL Server <c>rowversion</c>).
    /// </summary>
    public const string RevisionProperty = "Revision";

    /// <summary>
    /// The shadow column holding <c>provider:providerSubscriptionId</c> once a subscription is bound to a provider, under a
    /// unique index; set on save.
    /// </summary>
    public const string ProviderKeyProperty = "ProviderKey";

    /// <summary>The shadow column a background sweep claims a subscription with (see <see cref="SubscriptionSweepClaims"/>).</summary>
    public const string ClaimedUntilProperty = "ClaimedUntil";

    /// <summary>
    /// Maps plans, prices, subscriptions, invoices, payments, plan grants, subscriber overrides and the webhook
    /// inbox. Call it from <c>OnModelCreating</c>, and call
    /// <see cref="SubscriptionDbContextOptionsExtensions.UseSubscriptions(DbContextOptionsBuilder)"/> where you configure the context.
    /// </summary>
    /// <param name="modelBuilder">Your context's model builder.</param>
    /// <param name="configure">Changes the schema, table prefix, JSON column type or money precision.</param>
    /// <returns>The same model builder.</returns>
    public static ModelBuilder ApplySubscriptionModel(this ModelBuilder modelBuilder, Action<SubscriptionModelOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        var options = new SubscriptionModelOptions();
        configure?.Invoke(options);

        modelBuilder.ApplyConfiguration(new PlanConfiguration(options));
        modelBuilder.ApplyConfiguration(new PriceConfiguration(options));
        modelBuilder.ApplyConfiguration(new SubscriptionConfiguration(options));
        modelBuilder.ApplyConfiguration(new InvoiceConfiguration(options));
        modelBuilder.ApplyConfiguration(new PaymentConfiguration(options));
        modelBuilder.ApplyConfiguration(new PlanGrantConfiguration(options));
        modelBuilder.ApplyConfiguration(new SubscriberOverrideConfiguration(options));
        modelBuilder.ApplyConfiguration(new PaymentWebhookEventConfiguration(options));
        return modelBuilder;
    }
}
