using System.Text.Json;
using System.Text.RegularExpressions;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Polar;

/// <summary>
/// Polar's 422 answer (<c>{ "detail": [ { "loc": [...], "msg": "..." } ] }</c>) read into a conflict that names each
/// refused field with Polar's message, never the refused value.
/// </summary>
internal static partial class PolarRefusal
{
    private const string BodyField = "(body)";

    public static IReadOnlyList<(string Field, string Message)> Fields(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("detail", out var detail) || detail.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            return detail.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.Object)
                .Select(item => (Field: FieldOf(item), Message: Redact(PolarJson.Text(item, "msg") ?? string.Empty)))
                .Distinct()
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    // A 403 that names the subscription's state (ended, ending or not active) rather than the access token.
    public static bool IsAboutTheSubscription(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return PolarJson.Text(document.RootElement, "error") is "AlreadyCanceledSubscription" or "InactiveSubscription";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // A refused request is the caller's to fix, not an outage; each field carries Polar's reason.
    public static SubscriptionError ErrorFor(string body)
    {
        var fields = Fields(body);
        var errors = fields
            .GroupBy(f => f.Field, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(f => f.Message).ToArray(), StringComparer.Ordinal);
        var summary = fields.Count == 0 ? "no detail" : string.Join("; ", fields.Select(f => $"{f.Field}: {f.Message}"));
        return new SubscriptionError(SubscriptionErrorCodes.Conflict, $"Polar refused the request ({summary}).", errors.Count == 0 ? null : errors);
    }

    // The last named segment of the location: "customer_email" for ["body", "customer_email"].
    private static string FieldOf(JsonElement item)
    {
        if (!item.TryGetProperty("loc", out var loc) || loc.ValueKind != JsonValueKind.Array)
        {
            return BodyField;
        }

        var named = loc.EnumerateArray().Where(part => part.ValueKind == JsonValueKind.String).Select(part => part.GetString()).LastOrDefault(part => !string.IsNullOrEmpty(part));
        return named ?? BodyField;
    }

    // Polar's messages hold no secret, but a token- or secret-shaped value is never passed on whatever it says.
    private static string Redact(string text) => SecretShaped().Replace(text, "<redacted>");

    [GeneratedRegex(@"(whsec_|polar_[a-z]{1,4}_)[A-Za-z0-9+/=_-]+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex SecretShaped();
}
