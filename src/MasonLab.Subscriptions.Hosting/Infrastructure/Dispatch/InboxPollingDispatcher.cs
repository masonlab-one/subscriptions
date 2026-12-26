using MasonLab.Subscriptions.Hosting.Application.Interfaces;

namespace MasonLab.Subscriptions.Hosting.Infrastructure.Dispatch;

/// <summary>
/// The default dispatcher: does nothing, because the built-in worker polls the inbox for due deliveries. Replace it
/// when your own queue runs the processor.
/// </summary>
public sealed class InboxPollingDispatcher : IWebhookDispatcher
{
    /// <inheritdoc />
    public ValueTask DispatchAsync(Guid eventId, DateTime? notBefore, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
}
