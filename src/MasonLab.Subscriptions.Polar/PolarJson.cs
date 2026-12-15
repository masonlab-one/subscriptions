using System.Globalization;
using System.Text.Json;

namespace MasonLab.Subscriptions.Polar;

// Tolerant readers for Polar's bodies: a missing or null property reads as null, so a field Polar adds or drops never throws.
internal static class PolarJson
{
    public static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    // Metadata values are strings, numbers or booleans.
    public static string? Scalar(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
    }

    public static bool Flag(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    public static long? Number(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt64()
            : null;

    public static JsonElement? Child(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object
            ? value
            : null;

    public static string? Metadata(JsonElement element, string key) =>
        Child(element, "metadata") is { } metadata ? Scalar(metadata, key) : null;

    public static Guid? Id(string? value) => Guid.TryParse(value, out var id) ? id : null;

    public static DateTime? Instant(JsonElement element, string name) =>
        Text(element, name) is { } text
        && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var instant)
            ? instant.UtcDateTime
            : null;

    public static DateTime RequiredInstant(JsonElement element, string name) =>
        Instant(element, name) ?? throw new FormatException($"{name} is required.");

    public static string Currency(JsonElement element, string name) => (Text(element, name) ?? string.Empty).ToUpperInvariant();

    // The subscriber a Polar object names: its customer's external id, else the checkout's metadata.
    public static string? SubscriberOf(JsonElement data)
    {
        var external = Child(data, "customer") is { } customer ? Text(customer, "external_id") : null;
        return string.IsNullOrWhiteSpace(external) ? Metadata(data, PolarMetadata.SubscriberId) : external;
    }
}
