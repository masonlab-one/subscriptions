using MasonLab.Subscriptions.SharedKernel.Results;
using MasonLab.Webhooks.Signatures;

namespace MasonLab.Subscriptions.Stripe;

/// <summary>
/// Stripe's webhook signature: <c>Stripe-Signature: t=…,v1=…</c>, where each <c>v1</c> is the hex HMAC-SHA256 of
/// <c>"{t}.{body}"</c> under the endpoint's signing secret. Several <c>v1</c> values appear while a secret is rolled.
/// The check itself is MasonLab.Webhooks.Signatures' Stripe scheme.
/// </summary>
public static class StripeWebhookVerifier
{
    /// <summary>The signature header.</summary>
    public const string SignatureHeader = "Stripe-Signature";

    /// <summary>Checks a delivery against one or more secrets (the current one, and the one before a roll).</summary>
    /// <param name="secrets">The signing secrets (<c>whsec_…</c>), used as they are.</param>
    /// <param name="tolerance">How far the signed timestamp may be from <paramref name="now"/>.</param>
    /// <param name="headers">The delivery's headers.</param>
    /// <param name="body">The raw body, exactly as received.</param>
    /// <param name="now">The current time.</param>
    /// <returns>Null when a signature verifies; else the refusal, which never says which check failed.</returns>
    public static SubscriptionError? Verify(
        IEnumerable<string> secrets, TimeSpan tolerance, IReadOnlyDictionary<string, string> headers, ReadOnlySpan<byte> body, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentNullException.ThrowIfNull(headers);
        WebhookKey[] usable = [.. secrets.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => WebhookKey.FromText(s.Trim()))];
        if (usable.Length == 0)
        {
            return Refused();
        }

        // The scheme checks the timestamp window (a stale or future one is a replay of a captured delivery) and every
        // v1 signature against every secret in constant time.
        var verification = WebhookSchemes.Stripe.Verify(new WebhookRequest(headers, body.ToArray()), usable, now, tolerance);
        return verification.IsValid ? null : Refused();
    }

    /// <summary>The <c>Stripe-Signature</c> header Stripe sends for a body: for tests and fixtures.</summary>
    /// <param name="secret">The signing secret.</param>
    /// <param name="timestamp">The signing time, sent as <c>t=</c>.</param>
    /// <param name="body">The body.</param>
    /// <returns>The header to send with the body.</returns>
    public static IReadOnlyDictionary<string, string> Sign(string secret, DateTimeOffset timestamp, ReadOnlySpan<byte> body)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);
        return WebhookSchemes.Stripe.Sign(body, WebhookKey.FromText(secret), timestamp, string.Empty);
    }

    internal static string? Header(IReadOnlyDictionary<string, string> headers, string name)
    {
        if (headers.TryGetValue(name, out var value))
        {
            return value;
        }

        return headers.FirstOrDefault(pair => string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
    }

    private static SubscriptionError Refused() => SubscriptionError.Unauthorized("The webhook signature did not verify.");
}
