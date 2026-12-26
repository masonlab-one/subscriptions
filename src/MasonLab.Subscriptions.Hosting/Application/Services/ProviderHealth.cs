using System.Collections.Concurrent;
using MasonLab.Subscriptions.Hosting.Application.Models;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Hosting.Application.Services;

/// <summary>
/// Remembers providers that answered unavailable, so webhook processing and reconciliation wait instead of calling
/// them again at once. Kept in memory per process: after a restart every provider is tried again.
/// </summary>
/// <param name="cooldown">How long to wait when the refusal names no retry time.</param>
public sealed class ProviderHealth(TimeSpan cooldown)
{
    private readonly ConcurrentDictionary<string, ProviderHealthStatus> _down = new(StringComparer.Ordinal);

    /// <summary>Whether <paramref name="provider"/> may be called at <paramref name="now"/>.</summary>
    /// <param name="provider">The provider's name.</param>
    /// <param name="now">Now (UTC).</param>
    /// <returns>True unless it refused recently.</returns>
    public bool IsAvailable(string provider, DateTime now) => AvailableAt(provider, now) is null;

    /// <summary>When <paramref name="provider"/> may be called again, or null when it may be called now.</summary>
    /// <param name="provider">The provider's name.</param>
    /// <param name="now">Now (UTC).</param>
    /// <returns>The time (UTC), or null.</returns>
    public DateTime? AvailableAt(string provider, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (!_down.TryGetValue(provider, out var status))
        {
            return null;
        }

        if (status.Until > now)
        {
            return status.Until;
        }

        _down.TryRemove(new KeyValuePair<string, ProviderHealthStatus>(provider, status));
        return null;
    }

    /// <summary>Records a refusal: a <see cref="SubscriptionErrorCodes.ProviderUnavailable"/> one marks the provider down.</summary>
    /// <param name="provider">The provider's name.</param>
    /// <param name="error">The refusal.</param>
    /// <param name="now">Now (UTC).</param>
    public void Report(string provider, SubscriptionError error, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(error);
        if (error.Code != SubscriptionErrorCodes.ProviderUnavailable)
        {
            return;
        }

        var until = error.RetryAt is { } at && at > now ? at : now + cooldown;
        _down[provider] = new ProviderHealthStatus(provider, until, error.Message);
    }

    /// <summary>Clears a provider after a call succeeded.</summary>
    /// <param name="provider">The provider's name.</param>
    public void ReportAvailable(string provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _down.TryRemove(provider, out _);
    }

    /// <summary>Providers currently left alone, for a health check or dashboard.</summary>
    /// <param name="now">Now (UTC).</param>
    /// <returns>Their status.</returns>
    public IReadOnlyList<ProviderHealthStatus> Unavailable(DateTime now) =>
        [.. _down.Values.Where(s => s.Until > now).OrderBy(s => s.Provider, StringComparer.Ordinal)];
}
