using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;

// Values stored as one JSON column: text everywhere, or the type the options name (jsonb). Compared by content, so an
// in-place change is saved.
internal static class JsonColumns
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static PropertyBuilder<T> AsJson<T>(this PropertyBuilder<T> property, SubscriptionModelOptions options, Func<T> empty)
        where T : class
    {
        if (options.JsonColumnType is { } type)
        {
            property.HasColumnType(type);
        }

        return property.HasConversion(
            value => JsonSerializer.Serialize(value, Options),
            json => string.IsNullOrEmpty(json) ? empty() : JsonSerializer.Deserialize<T>(json, Options) ?? empty(),
            new ValueComparer<T>(
                (left, right) => JsonSerializer.Serialize(left, Options) == JsonSerializer.Serialize(right, Options),
                value => JsonSerializer.Serialize(value, Options).GetHashCode(StringComparison.Ordinal),
                value => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Options), Options)!));
    }

    public static PropertyBuilder<T?> AsNullableJson<T>(this PropertyBuilder<T?> property, SubscriptionModelOptions options)
        where T : class
    {
        if (options.JsonColumnType is { } type)
        {
            property.HasColumnType(type);
        }

        return property.HasConversion(
            value => value == null ? null : JsonSerializer.Serialize(value, Options),
            json => string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<T>(json, Options),
            new ValueComparer<T?>(
                (left, right) => JsonSerializer.Serialize(left, Options) == JsonSerializer.Serialize(right, Options),
                value => value == null ? 0 : JsonSerializer.Serialize(value, Options).GetHashCode(StringComparison.Ordinal),
                value => value == null ? null : JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Options), Options)));
    }
}
