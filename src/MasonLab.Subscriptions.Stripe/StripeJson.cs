using System.Text.Json;

namespace MasonLab.Subscriptions.Stripe;

// Tolerant readers for Stripe's bodies: a missing or null property reads as null, so a field Stripe adds or drops never throws.
internal static class StripeJson
{
    public static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    public static bool Flag(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    public static long? Number(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt64(out var number)
            ? number
            : null;

    public static JsonElement? Child(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object
            ? value
            : null;

    // A list object's data, or an array property.
    public static IEnumerable<JsonElement> Items(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
        {
            return [];
        }

        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("data", out var data))
        {
            value = data;
        }

        return value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().ToList() : [];
    }

    // An expandable field: the id string, or the expanded object's id.
    public static string? IdOf(JsonElement element, string name) =>
        Text(element, name) ?? (Child(element, name) is { } expanded ? Text(expanded, "id") : null);

    public static string? Metadata(JsonElement element, string key) =>
        Child(element, "metadata") is { } metadata ? Text(metadata, key) : null;

    public static Guid? Id(string? value) => Guid.TryParse(value, out var id) ? id : null;

    // Stripe's times are Unix seconds.
    public static DateTime? Instant(JsonElement element, string name) =>
        Number(element, name) is { } seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime : null;

    public static string Currency(JsonElement element, string name) => (Text(element, name) ?? string.Empty).ToUpperInvariant();

    public static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
