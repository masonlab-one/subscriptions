using System.Net;
using System.Text.Json;
using MasonLab.Subscriptions.SharedKernel.Results;
using static MasonLab.Subscriptions.Stripe.StripeJson;

namespace MasonLab.Subscriptions.Stripe;

/// <summary>
/// Stripe's error body (<c>{ "error": { "type", "code", "decline_code", "param", "message" } }</c>) read into an error
/// the caller can act on. A refused field is named with Stripe's code, never the refused value.
/// </summary>
internal static class StripeRefusal
{
    public static SubscriptionError ErrorFor(HttpStatusCode status, string body)
    {
        var (type, code, decline, param) = Read(body);
        var reason = decline ?? code ?? type ?? "no detail";
        var fields = param is null ? null : new Dictionary<string, string[]>(StringComparer.Ordinal) { [param] = [code ?? "invalid"] };
        return status switch
        {
            HttpStatusCode.PaymentRequired =>
                new SubscriptionError(SubscriptionErrorCodes.Conflict, $"Stripe could not take the payment ({reason}); nothing changed.", fields),
            HttpStatusCode.Conflict =>
                new SubscriptionError(SubscriptionErrorCodes.Conflict, $"Stripe refused a conflicting request ({reason}).", fields),
            HttpStatusCode.NotFound => SubscriptionError.NotFound($"Stripe has no such object ({reason})."),
            _ => new SubscriptionError(SubscriptionErrorCodes.Conflict, $"Stripe refused the request ({reason}{(param is null ? string.Empty : ", " + param)}).", fields),
        };
    }

    private static (string? Type, string? Code, string? Decline, string? Param) Read(string body)
    {
        try
        {
            var root = Parse(string.IsNullOrEmpty(body) ? "{}" : body);
            return Child(root, "error") is { } error
                ? (Text(error, "type"), Text(error, "code"), Text(error, "decline_code"), Text(error, "param"))
                : (null, null, null, null);
        }
        catch (JsonException)
        {
            return (null, null, null, null);
        }
    }
}
