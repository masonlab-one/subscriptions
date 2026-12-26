namespace MasonLab.Subscriptions.Hosting.Application.Interfaces;

/// <summary>
/// Hands a stored delivery to whatever runs <see cref="Services.WebhookProcessor.ProcessAsync"/> for it: a durable
/// message queue, a job scheduler, or nothing at all when the built-in worker polls the inbox (the default).
/// </summary>
public interface IWebhookDispatcher
{
    /// <summary>Asks for the delivery to be processed, not before <paramref name="notBefore"/> when given.</summary>
    /// <param name="eventId">The inbox row's id.</param>
    /// <param name="notBefore">The earliest time to process it (UTC); null for now.</param>
    /// <param name="cancellationToken">Cancels the hand-off.</param>
    /// <returns>A task that completes when the request is durable.</returns>
    ValueTask DispatchAsync(Guid eventId, DateTime? notBefore, CancellationToken cancellationToken = default);
}
