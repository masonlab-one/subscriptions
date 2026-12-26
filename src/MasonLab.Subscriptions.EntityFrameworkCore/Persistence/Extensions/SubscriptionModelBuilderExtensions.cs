using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;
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
    /// The shadow column holding <see cref="ProviderKeyFor"/> once a subscription is bound to a provider, under a unique
    /// index; set on save. Find a bound subscription by it, since the provider's id itself is not indexed.
    /// </summary>
    public const string ProviderKeyProperty = "ProviderKey";

    /// <summary>The length of <see cref="ProviderKeyProperty"/>: a SHA-256 hash in lower-case hex.</summary>
    public const int ProviderKeyLength = 64;

    /// <summary>The <see cref="ProviderKeyProperty"/> value of a subscription bound to a provider's subscription.</summary>
    /// <param name="provider">The provider's name.</param>
    /// <param name="providerSubscriptionId">The provider's subscription id.</param>
    /// <returns>SHA-256 of <c>provider:providerSubscriptionId</c> (UTF-8), in lower-case hex.</returns>
    public static string ProviderKeyFor(string provider, string providerSubscriptionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerSubscriptionId);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(provider + ":" + providerSubscriptionId)));
    }

    /// <summary>The shadow column a background sweep claims a subscription with (see <see cref="SubscriptionSweepClaims"/>).</summary>
    public const string ClaimedUntilProperty = "ClaimedUntil";

    /// <summary>The name of the query filter <see cref="SubscriptionModelOptions.SubscriberFilter"/> adds.</summary>
    public const string SubscriberFilterName = "MasonLab.Subscriptions.Subscriber";

    /// <summary>
    /// Maps plans, prices, subscriptions, invoices, payments, plan grants, pricing-card lines, subscriber overrides, the webhook
    /// inbox and invoice number sequences. Call it from <c>OnModelCreating</c>, and call
    /// <see cref="SubscriptionDbContextOptionsExtensions.UseSubscriptions(DbContextOptionsBuilder)"/> where you configure the context.
    /// </summary>
    /// <param name="modelBuilder">Your context's model builder.</param>
    /// <param name="configure">Changes the schema, table prefix, JSON column type, money precision, column naming or subscriber filter.</param>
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
        modelBuilder.ApplyConfiguration(new PlanFeatureLineConfiguration(options));
        modelBuilder.ApplyConfiguration(new SubscriberOverrideConfiguration(options));
        modelBuilder.ApplyConfiguration(new PaymentWebhookEventConfiguration(options));
        modelBuilder.ApplyConfiguration(new InvoiceSequenceConfiguration(options));

        if (options.SubscriberFilter is { } filter)
        {
            FilterBySubscriber<Subscription>(modelBuilder, s => s.SubscriberId, filter);
            FilterBySubscriber<Invoice>(modelBuilder, i => i.SubscriberId, filter);
            FilterBySubscriber<Payment>(modelBuilder, p => p.SubscriberId, filter);
            FilterBySubscriber<SubscriberOverride>(modelBuilder, o => o.SubscriberId, filter);
        }

        if (options.ColumnNaming == ColumnNaming.SnakeCase)
        {
            foreach (var type in EngineTypes)
            {
                foreach (var property in modelBuilder.Entity(type).Metadata.GetProperties())
                {
                    property.SetColumnName(ToSnakeCase(property.GetColumnName()));
                }
            }
        }

        return modelBuilder;
    }

    private static readonly Type[] EngineTypes =
    [
        typeof(Plan), typeof(Price), typeof(Subscription), typeof(Invoice), typeof(Payment), typeof(PlanGrant),
        typeof(PlanFeatureLine), typeof(SubscriberOverride), typeof(PaymentWebhookEvent), typeof(InvoiceSequence),
    ];

    // entity => filter(entity.SubscriberId), keeping the app's own expression (and its context references) intact.
    private static void FilterBySubscriber<TEntity>(ModelBuilder modelBuilder, Expression<Func<TEntity, string>> subscriber, Expression<Func<string, bool>> filter)
        where TEntity : class
    {
        var body = new ParameterReplacer(filter.Parameters[0], subscriber.Body).Visit(filter.Body);
        modelBuilder.Entity<TEntity>().HasQueryFilter(SubscriberFilterName, Expression.Lambda<Func<TEntity, bool>>(body, subscriber.Parameters));
    }

    // PascalCase and camelCase to snake_case: "SubscriberId" -> "subscriber_id", "IntroPriceId" -> "intro_price_id".
    internal static string ToSnakeCase(string name)
    {
        var text = new StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c))
            {
                var startsWord = i > 0 && name[i - 1] != '_'
                    && (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1])));
                if (startsWord)
                {
                    text.Append('_');
                }

                text.Append(char.ToLowerInvariant(c));
            }
            else
            {
                text.Append(c);
            }
        }

        return text.ToString();
    }

    private sealed class ParameterReplacer(ParameterExpression parameter, Expression replacement) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == parameter ? replacement : base.VisitParameter(node);
    }
}
