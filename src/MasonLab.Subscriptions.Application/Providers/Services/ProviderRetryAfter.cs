using System.Globalization;

namespace MasonLab.Subscriptions.Application.Providers.Services;

/// <summary>
/// Until when a throttled provider call should not be repeated, from its <c>Retry-After</c> header (seconds or an HTTP
/// date), bounded so a missing or odd header neither hammers the provider nor parks the work for long.
/// </summary>
public static class ProviderRetryAfter
{
    /// <summary>The header name.</summary>
    public const string Header = "Retry-After";

    /// <summary>The wait when the provider names none: one rate-limit window.</summary>
    public static readonly TimeSpan Default = TimeSpan.FromSeconds(60);

    /// <summary>The shortest wait returned.</summary>
    public static readonly TimeSpan Shortest = TimeSpan.FromSeconds(1);

    /// <summary>The longest wait returned.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(15);

    /// <summary>
    /// The instant to call again: <paramref name="now"/> plus the header's wait, between <see cref="Shortest"/> and
    /// <see cref="Longest"/>; <see cref="Default"/> when the header is missing or unreadable.
    /// </summary>
    /// <param name="headerValue">The <c>Retry-After</c> value: delay seconds or an RFC 1123 date.</param>
    /// <param name="now">The current time (UTC).</param>
    /// <returns>When to call again (UTC).</returns>
    public static DateTime Until(string? headerValue, DateTime now)
    {
        var value = headerValue?.Trim();
        TimeSpan wait;
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
        {
            wait = TimeSpan.FromSeconds(seconds);
        }
        else if (DateTimeOffset.TryParseExact(value, "r", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at))
        {
            wait = at.UtcDateTime - now;
        }
        else
        {
            wait = Default;
        }

        return now + TimeSpan.FromTicks(Math.Clamp(wait.Ticks, Shortest.Ticks, Longest.Ticks));
    }
}
