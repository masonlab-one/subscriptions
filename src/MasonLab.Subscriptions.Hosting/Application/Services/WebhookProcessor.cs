using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Hosting.Application.Interfaces;
using MasonLab.Subscriptions.Hosting.Application.Models;
using MasonLab.Subscriptions.Infrastructure.Payments;
using MasonLab.Subscriptions.SharedKernel.Enums;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MasonLab.Subscriptions.Hosting.Application.Services;

/// <summary>
/// Processes stored webhook deliveries: claim, map, read the subscription back from the provider, apply, record the
/// outcome. Each call is one unit of work that is safe to run twice, so a queue's message handler can call
/// <see cref="ProcessAsync"/> directly.
/// </summary>
public sealed partial class WebhookProcessor
{
    private readonly PaymentProviderRegistry _providers;
    private readonly IWebhookInbox _inbox;
    private readonly IWebhookDispatcher _dispatcher;
    private readonly IProviderEventApplier _applier;
    private readonly IReadOnlyList<IProviderEventConsumer> _consumers;
    private readonly ProviderHealth _health;
    private readonly SubscriptionHostingOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<WebhookProcessor> _logger;

    /// <summary>Creates the processor.</summary>
    /// <param name="providers">The registered providers.</param>
    /// <param name="inbox">Where deliveries are kept.</param>
    /// <param name="dispatcher">Schedules retries.</param>
    /// <param name="applier">Applies subscription reports, orders and disputes.</param>
    /// <param name="consumers">Consumers for other kinds, first match wins.</param>
    /// <param name="health">Which providers are down.</param>
    /// <param name="options">Hosting options.</param>
    /// <param name="time">The clock.</param>
    /// <param name="logger">The log.</param>
    public WebhookProcessor(
        PaymentProviderRegistry providers,
        IWebhookInbox inbox,
        IWebhookDispatcher dispatcher,
        IProviderEventApplier applier,
        IEnumerable<IProviderEventConsumer> consumers,
        ProviderHealth health,
        IOptions<SubscriptionHostingOptions> options,
        TimeProvider time,
        ILogger<WebhookProcessor> logger)
    {
        ArgumentNullException.ThrowIfNull(consumers);
        ArgumentNullException.ThrowIfNull(options);
        _providers = providers;
        _inbox = inbox;
        _dispatcher = dispatcher;
        _applier = applier;
        _consumers = [.. consumers];
        _health = health;
        _options = options.Value;
        _time = time;
        _logger = logger;
    }

    /// <summary>Processes one delivery, if it is still pending and nobody else holds it.</summary>
    /// <param name="eventId">The inbox row's id.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The outcome recorded, or null when the delivery was not claimed (done already, or held elsewhere).</returns>
    public async Task<WebhookOutcome?> ProcessAsync(Guid eventId, CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var entry = await _inbox.ClaimAsync(eventId, now, _options.WebhookLease, cancellationToken).ConfigureAwait(false);
        if (entry is null)
        {
            return null;
        }

        WebhookApplyResult result;
        try
        {
            result = await ApplyAsync(entry, now, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // A concurrent save, a lost connection or a bug: retried, and kept on the row if it keeps happening.
            LogFailed(exception, entry.Id, entry.Provider);
            result = WebhookApplyResult.Retry($"{exception.GetType().Name}: {exception.Message}");
        }

        var completion = Complete(entry, result, _time.GetUtcNow().UtcDateTime);
        await _inbox.CompleteAsync(entry.Id, completion, _time.GetUtcNow().UtcDateTime, CancellationToken.None).ConfigureAwait(false);
        if (completion.Outcome == WebhookOutcome.Pending)
        {
            await _dispatcher.DispatchAsync(entry.Id, completion.NextAttemptAt, CancellationToken.None).ConfigureAwait(false);
        }

        return completion.Outcome;
    }

    /// <summary>Processes up to <see cref="SubscriptionHostingOptions.BatchSize"/> due deliveries, one after another.</summary>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>How many were claimed and processed.</returns>
    public async Task<int> ProcessDueAsync(CancellationToken cancellationToken = default)
    {
        var due = await _inbox.ListDueAsync(_time.GetUtcNow().UtcDateTime, _options.BatchSize, cancellationToken).ConfigureAwait(false);
        var processed = 0;
        foreach (var id in due)
        {
            var outcome = await ProcessAsync(id, cancellationToken).ConfigureAwait(false);
            processed += outcome is null ? 0 : 1;
        }

        return processed;
    }

    /// <summary>Reopens an unmatched or failed delivery and dispatches it again: the staff "replay" action.</summary>
    /// <param name="eventId">The inbox row's id.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>True when it was reopened.</returns>
    public async Task<bool> ReplayAsync(Guid eventId, CancellationToken cancellationToken = default)
    {
        if (!await _inbox.ReopenAsync(eventId, _time.GetUtcNow().UtcDateTime, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        await _dispatcher.DispatchAsync(eventId, null, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Dispatches again every delivery pending longer than <see cref="SubscriptionHostingOptions.StaleAfter"/>.</summary>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>How many were dispatched.</returns>
    public async Task<int> RequeueStaleAsync(CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var stale = await _inbox.ListStaleAsync(now - _options.StaleAfter, now, _options.BatchSize, cancellationToken).ConfigureAwait(false);
        foreach (var id in stale)
        {
            await _dispatcher.DispatchAsync(id, null, cancellationToken).ConfigureAwait(false);
        }

        return stale.Count;
    }

    private async Task<WebhookApplyResult> ApplyAsync(WebhookInboxEntry entry, DateTime now, CancellationToken cancellationToken)
    {
        var receiver = _providers.Resolve<IPaymentEventReceiver>(entry.Provider);
        if (!receiver.IsSuccess)
        {
            return WebhookApplyResult.From(receiver.Error!);
        }

        var facts = await receiver.Value!.MapEventAsync(entry.Envelope, cancellationToken).ConfigureAwait(false);
        if (!facts.IsSuccess)
        {
            _health.Report(entry.Provider, facts.Error!, now);
            return WebhookApplyResult.From(facts.Error!);
        }

        var kind = facts.Value!.Kind;
        if (kind == PaymentEventKind.Ignored)
        {
            return WebhookApplyResult.Ignored($"Event type {entry.Envelope.EventType} is not acted on.");
        }

        if (receiver.Value is IPaymentEventResolver resolver)
        {
            if (_health.AvailableAt(entry.Provider, now) is { } resolveAt)
            {
                return WebhookApplyResult.Retry($"{entry.Provider} is unavailable until {resolveAt:O}.") with { RetryAt = resolveAt };
            }

            var resolved = await resolver.ResolveAsync(entry.Envelope, facts.Value, cancellationToken).ConfigureAwait(false);
            if (!resolved.IsSuccess)
            {
                _health.Report(entry.Provider, resolved.Error!, now);
                return WebhookApplyResult.From(resolved.Error!);
            }

            facts = resolved;
            kind = facts.Value!.Kind;
            if (kind == PaymentEventKind.Ignored)
            {
                return WebhookApplyResult.Ignored($"Event type {entry.Envelope.EventType} is not acted on.");
            }
        }

        ProviderSubscriptionState? state = null;
        if (facts.Value.ProviderSubscriptionId is { } subscriptionId && kind is PaymentEventKind.Subscription or PaymentEventKind.OrderPaid)
        {
            if (_health.AvailableAt(entry.Provider, now) is { } availableAt)
            {
                return WebhookApplyResult.Retry($"{entry.Provider} is unavailable until {availableAt:O}.") with { RetryAt = availableAt };
            }

            // Events arrive out of order and get replayed: apply what the provider says now, not what the event carried.
            var read = await receiver.Value.GetSubscriptionAsync(subscriptionId, cancellationToken).ConfigureAwait(false);
            if (!read.IsSuccess)
            {
                _health.Report(entry.Provider, read.Error!, now);
                return WebhookApplyResult.From(read.Error!);
            }

            _health.ReportAvailable(entry.Provider);
            state = read.Value;
        }

        var providerEvent = new ProviderEvent(entry, facts.Value, state);
        WebhookApplyResult applied;
        if (_consumers.FirstOrDefault(h => h.Accepts(kind)) is { } consumer)
        {
            applied = await consumer.ConsumeAsync(providerEvent, cancellationToken).ConfigureAwait(false);
        }
        else if (kind is PaymentEventKind.Subscription or PaymentEventKind.OrderPaid or PaymentEventKind.Dispute)
        {
            applied = await _applier.ApplyAsync(providerEvent, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            return WebhookApplyResult.Failed($"No consumer is registered for {kind} events; add one and replay.");
        }

        return applied.Outcome == WebhookOutcome.Applied && receiver.Value is IPaymentEventConfirmation confirmation
            ? await ConfirmAsync(confirmation, entry.Provider, facts.Value, applied, now, cancellationToken).ConfigureAwait(false)
            : applied;
    }

    // The changes are saved; the provider hears of them before the delivery is marked processed. A failure is retried,
    // which applies the event again: an applier skips a report it already applied, so only the confirmation repeats.
    private async Task<WebhookApplyResult> ConfirmAsync(
        IPaymentEventConfirmation confirmation, string provider, PaymentEventFacts facts, WebhookApplyResult applied, DateTime now,
        CancellationToken cancellationToken)
    {
        if (await confirmation.ConfirmAsync(facts, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            _health.Report(provider, refused, now);
            return WebhookApplyResult.From(refused);
        }

        return applied;
    }

    private WebhookCompletion Complete(WebhookInboxEntry entry, WebhookApplyResult result, DateTime now)
    {
        if (result.Outcome != WebhookOutcome.Failed || !result.Transient)
        {
            return new WebhookCompletion(result.Outcome, result.Message, null);
        }

        return _options.NextAttempt(entry.Attempts + 1, now, result.RetryAt) is { } retryAt
            ? new WebhookCompletion(WebhookOutcome.Pending, result.Message, retryAt)
            : new WebhookCompletion(WebhookOutcome.Failed, result.Message, null);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Webhook delivery {EventId} from {Provider} failed.")]
    private partial void LogFailed(Exception exception, Guid eventId, string provider);
}
