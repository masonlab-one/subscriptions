using MasonLab.Subscriptions.Hosting.Application.Models;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Hosting.Application.Interfaces;

/// <summary>
/// Takes kinds of provider events the default applier leaves alone (one-off orders, refunds), or takes over a kind it
/// handles. The first registered consumer that accepts a kind wins.
/// </summary>
public interface IProviderEventConsumer
{
    /// <summary>Whether this consumer takes events of <paramref name="kind"/>.</summary>
    /// <param name="kind">The event's kind.</param>
    /// <returns>True to take them.</returns>
    bool Accepts(PaymentEventKind kind);

    /// <summary>Applies one event. Must be safe to run twice for the same event.</summary>
    /// <param name="providerEvent">The mapped event.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>What it did.</returns>
    Task<WebhookApplyResult> ConsumeAsync(ProviderEvent providerEvent, CancellationToken cancellationToken = default);
}
