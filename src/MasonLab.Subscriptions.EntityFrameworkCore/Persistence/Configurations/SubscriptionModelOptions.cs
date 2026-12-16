using System.Linq.Expressions;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;

/// <summary>How <see cref="SubscriptionModelBuilderExtensions.ApplySubscriptionModel"/> names and types the tables.</summary>
public sealed class SubscriptionModelOptions
{
    /// <summary>The schema for every table; null for the provider's default.</summary>
    public string? Schema { get; set; }

    /// <summary>Put in front of every table name when set; null (the default) leaves the names as they are.</summary>
    public string? TablePrefix { get; set; }

    /// <summary>
    /// The column type for JSON values (provider ids, bands, invoice lines); null stores them as text. Use <c>jsonb</c> on
    /// PostgreSQL.
    /// </summary>
    public string? JsonColumnType { get; set; }

    /// <summary>The precision of money columns. Default: 18.</summary>
    public int MoneyPrecision { get; set; } = 18;

    /// <summary>The scale of money columns. Default: 4.</summary>
    public int MoneyScale { get; set; } = 4;

    /// <summary>How columns are named. Default: <see cref="ColumnNaming.AsIs"/>; table names are always snake_case.</summary>
    public ColumnNaming ColumnNaming { get; set; }

    /// <summary>
    /// Scopes every query on subscriptions, invoices, payments and subscriber overrides to the subscribers this predicate
    /// accepts, as a named query filter (<see cref="SubscriptionModelBuilderExtensions.SubscriberFilterName"/>). Null (the
    /// default) adds no filter. Reference your context's own members in it to read the current owner per query.
    /// </summary>
    /// <example>
    /// <code>o.SubscriberFilter = subscriberId => CurrentSubscriberId == null || subscriberId == CurrentSubscriberId;</code>
    /// </example>
    /// <remarks>
    /// Background work that spans every subscriber (the sweep claims) ignores this filter. Elsewhere, skip it with
    /// <c>IgnoreQueryFilters([SubscriptionModelBuilderExtensions.SubscriberFilterName])</c>.
    /// </remarks>
    public Expression<Func<string, bool>>? SubscriberFilter { get; set; }
}
