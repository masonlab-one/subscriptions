namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;

/// <summary>The column lengths every mapping shares.</summary>
internal static class ColumnLengths
{
    /// <summary>An enum stored as its name.</summary>
    public const int Enum = 32;

    /// <summary>A feature key or payment method.</summary>
    public const int Key = 64;

    /// <summary>A subscriber id.</summary>
    public const int Subscriber = 128;

    /// <summary>An id a payment provider issued.</summary>
    public const int ProviderId = 128;
}
