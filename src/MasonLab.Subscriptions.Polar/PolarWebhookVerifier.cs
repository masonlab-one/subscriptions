using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Polar;

/// <summary>
/// Standard Webhooks verification of a Polar delivery: HMAC-SHA256 over <c>{id}.{timestamp}.{body}</c>, compared in
/// constant time, with a timestamp window against replays.
/// </summary>
public static class PolarWebhookVerifier
{
    /// <summary>The delivery id header; also the event id to store against redeliveries.</summary>
    public const string IdHeader = "webhook-id";

    /// <summary>The Unix-seconds timestamp header.</summary>
    public const string TimestampHeader = "webhook-timestamp";

    /// <summary>The signature header: space-separated <c>v1,&lt;base64&gt;</c> entries.</summary>
    public const string SignatureHeader = "webhook-signature";

    private const string SecretPrefix = "whsec_";

    private const string SignatureVersion = "v1,";

    /// <summary>The HMAC key of <paramref name="secret"/> under the scheme its creation date selects.</summary>
    /// <param name="secret">The secret as Polar shows it.</param>
    /// <param name="createdAt">When it was created; null for a current secret.</param>
    /// <returns>The key; empty when the secret cannot be one, so nothing verifies against it.</returns>
    public static byte[] KeyFor(string secret, DateTimeOffset? createdAt)
    {
        ArgumentNullException.ThrowIfNull(secret);
        if (createdAt < PolarOptions.StandardWebhooksSecretsSince)
        {
            return Encoding.UTF8.GetBytes(secret);
        }

        var encoded = secret.StartsWith(SecretPrefix, StringComparison.Ordinal) ? secret[SecretPrefix.Length..] : secret;
        var buffer = new byte[encoded.Length];
        return Convert.TryFromBase64String(encoded, buffer, out var written) ? buffer[..written] : [];
    }

    /// <summary>The keys a previous secret may sign with: its creation date is not kept, so both schemes.</summary>
    /// <param name="secret">The secret before the last rotation.</param>
    /// <returns>Both candidate keys.</returns>
    public static byte[][] KeysForPrevious(string secret) =>
        [KeyFor(secret, null), KeyFor(secret, DateTimeOffset.MinValue)];

    /// <summary>Checks a delivery against any of <paramref name="keys"/>.</summary>
    /// <param name="keys">The keys that may have signed it (the current secret's, then a previous one's).</param>
    /// <param name="tolerance">How far the timestamp may be from <paramref name="now"/>.</param>
    /// <param name="headers">The request headers; names are matched case-insensitively.</param>
    /// <param name="body">The raw body, exactly as received.</param>
    /// <param name="now">The current time.</param>
    /// <returns>Null when it verifies and is fresh; otherwise an <see cref="SubscriptionErrorCodes.Unauthorized"/> error.</returns>
    public static SubscriptionError? Verify(
        IReadOnlyCollection<byte[]> keys,
        TimeSpan tolerance,
        IReadOnlyDictionary<string, string> headers,
        ReadOnlySpan<byte> body,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(headers);
        byte[][] usable = [.. keys.Where(key => key is { Length: > 0 })];
        if (usable.Length == 0
            || Header(headers, IdHeader) is not { } id || string.IsNullOrWhiteSpace(id)
            || !long.TryParse(Header(headers, TimestampHeader), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || Header(headers, SignatureHeader) is not { } signatures)
        {
            return Refused();
        }

        // A stale or future timestamp is a replay of a captured delivery, whatever its signature.
        if (Math.Abs(now.ToUnixTimeSeconds() - seconds) > tolerance.TotalSeconds)
        {
            return Refused();
        }

        // During a rotation the previous secret still verifies, until it is cleared.
        var expected = new List<byte[]>(usable.Length);
        foreach (var key in usable)
        {
            expected.Add(Sign(key, id, seconds, body));
        }

        foreach (var candidate in signatures.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (candidate.StartsWith(SignatureVersion, StringComparison.Ordinal)
                && TryDecode(candidate[SignatureVersion.Length..], out var signature)
                && expected.Exists(sign => CryptographicOperations.FixedTimeEquals(signature, sign)))
            {
                return null;
            }
        }

        return Refused();
    }

    /// <summary>The raw HMAC-SHA256 signature Standard Webhooks puts after <c>v1,</c> (base64).</summary>
    /// <param name="key">The key.</param>
    /// <param name="id">The <c>webhook-id</c>.</param>
    /// <param name="timestamp">The <c>webhook-timestamp</c>.</param>
    /// <param name="body">The raw body.</param>
    /// <returns>The signature bytes.</returns>
    public static byte[] Sign(byte[] key, string id, long timestamp, ReadOnlySpan<byte> body)
    {
        var prefix = Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{id}.{timestamp}."));
        var content = new byte[prefix.Length + body.Length];
        prefix.CopyTo(content, 0);
        body.CopyTo(content.AsSpan(prefix.Length));
        return HMACSHA256.HashData(key, content);
    }

    internal static string? Header(IReadOnlyDictionary<string, string> headers, string name)
    {
        if (headers.TryGetValue(name, out var value))
        {
            return value;
        }

        return headers.FirstOrDefault(pair => string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
    }

    private static bool TryDecode(string value, out byte[] bytes)
    {
        var buffer = new byte[value.Length];
        if (!Convert.TryFromBase64String(value, buffer, out var written) || written == 0)
        {
            bytes = [];
            return false;
        }

        bytes = buffer[..written];
        return true;
    }

    private static SubscriptionError Refused() => SubscriptionError.Unauthorized("The webhook signature did not verify.");
}
