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
}
