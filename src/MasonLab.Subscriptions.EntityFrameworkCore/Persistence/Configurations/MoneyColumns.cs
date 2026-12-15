using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;

/// <summary>Money columns at the precision and scale the options set.</summary>
internal static class MoneyColumns
{
    /// <summary>Gives <paramref name="property"/> the money precision and scale of <paramref name="options"/>.</summary>
    public static void Money<T>(PropertyBuilder<T> property, SubscriptionModelOptions options) =>
        property.HasPrecision(options.MoneyPrecision, options.MoneyScale);
}
