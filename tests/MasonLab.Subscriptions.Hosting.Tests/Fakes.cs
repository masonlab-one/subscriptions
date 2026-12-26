using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Hosting.Application.Interfaces;
using MasonLab.Subscriptions.Hosting.Application.Models;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Hosting.Tests;

/// <summary>A clock the test moves by hand.</summary>
internal sealed class ManualTime(DateTime start) : TimeProvider
{
    public DateTime Now { get; set; } = start;

    public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
}

/// <summary>
/// A provider whose events are looked up by their body: the test registers what each body maps to and what reading a
/// subscription back returns.
/// </summary>
internal sealed class FakeProvider : IPaymentEventReceiver, IPaymentEventResolver, IPaymentEventConfirmation, IPaymentCustomerSubscriptions
{
    public const string Secret = "valid";

    public string Name => PaymentProviders.Polar;

    public Dictionary<string, PaymentEventFacts> Events { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, ProviderSubscriptionState> Subscriptions { get; } = new(StringComparer.Ordinal);

    public Queue<SubscriptionError> ReadFailures { get; } = new();

    public int Reads { get; private set; }

    /// <summary>Events whose facts the provider completes with a call back, keyed by event id.</summary>
    public Dictionary<string, PaymentEventFacts> Resolved { get; } = new(StringComparer.Ordinal);

    public Queue<SubscriptionError> ResolveFailures { get; } = new();

    public Dictionary<string, List<ProviderSubscriptionState>> Listed { get; } = new(StringComparer.Ordinal);

    public Task<Result<IReadOnlyList<ProviderSubscriptionState>>> ListCustomerSubscriptionsAsync(string subscriberId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Result.Success<IReadOnlyList<ProviderSubscriptionState>>(Listed.TryGetValue(subscriberId, out var listed) ? listed : []));

    public List<PaymentEventFacts> Confirmed { get; } = [];

    public Queue<SubscriptionError> ConfirmFailures { get; } = new();

    public Task<SubscriptionError?> ConfirmAsync(PaymentEventFacts facts, CancellationToken cancellationToken = default)
    {
        if (ConfirmFailures.TryDequeue(out var failure))
        {
            return Task.FromResult<SubscriptionError?>(failure);
        }

        Confirmed.Add(facts);
        return Task.FromResult<SubscriptionError?>(null);
    }

    public Task<Result<PaymentEventFacts>> ResolveAsync(PaymentWebhookEnvelope envelope, PaymentEventFacts facts, CancellationToken cancellationToken = default)
    {
        if (ResolveFailures.TryDequeue(out var failure))
        {
            return Task.FromResult(Result.Failure<PaymentEventFacts>(failure));
        }

        return Task.FromResult(Result.Success(Resolved.TryGetValue(envelope.ProviderEventId, out var resolved) ? resolved : facts));
    }

    public Result<PaymentWebhookEnvelope> VerifyWebhook(PaymentWebhookDelivery delivery)
    {
        if (!delivery.Headers.TryGetValue("signature", out var signature) || signature != Secret)
        {
            return Result.Failure<PaymentWebhookEnvelope>(SubscriptionError.Unauthorized("Bad signature."));
        }

        var body = System.Text.Encoding.UTF8.GetString(delivery.Body.Span);
        // The body is the event id; the stored payload is JSON, as a jsonb column requires.
        return Result.Success(new PaymentWebhookEnvelope(body, "test." + body, System.Text.Json.JsonSerializer.Serialize(new { id = body })));
    }

    public Result<PaymentEventFacts> MapEvent(PaymentWebhookEnvelope envelope) =>
        Events.TryGetValue(envelope.ProviderEventId, out var facts)
            ? Result.Success(facts)
            : Result.Success(PaymentEventFacts.Ignored);

    public Task<Result<ProviderSubscriptionState>> GetSubscriptionAsync(string providerSubscriptionId, CancellationToken cancellationToken = default)
    {
        Reads++;
        if (ReadFailures.TryDequeue(out var failure))
        {
            return Task.FromResult(Result.Failure<ProviderSubscriptionState>(failure));
        }

        return Task.FromResult(Subscriptions.TryGetValue(providerSubscriptionId, out var state)
            ? Result.Success(state)
            : Result.Failure<ProviderSubscriptionState>(SubscriptionError.NotFound($"No subscription {providerSubscriptionId}.")));
    }

    public static PaymentWebhookDelivery Delivery(string body, string signature = Secret) =>
        new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["signature"] = signature }, System.Text.Encoding.UTF8.GetBytes(body));
}

/// <summary>How many refunds one test's consumer took.</summary>
internal sealed class RefundTally
{
    public int Count { get; set; }
}

/// <summary>Takes refunds and counts them.</summary>
internal sealed class RefundCounter(RefundTally tally) : IProviderEventConsumer
{
    public bool Accepts(PaymentEventKind kind) => kind == PaymentEventKind.Refund;

    public Task<WebhookApplyResult> ConsumeAsync(ProviderEvent providerEvent, CancellationToken cancellationToken = default)
    {
        tally.Count++;
        return Task.FromResult(WebhookApplyResult.Applied);
    }
}

/// <summary>Records reminders.</summary>
internal sealed class RecordingNotifier : ISubscriptionNotifier
{
    public List<(Guid SubscriptionId, SubscriptionAction Reminder)> Sent { get; } = [];

    public Task NotifyAsync(Domain.Entities.Subscription subscription, SubscriptionAction reminder, CancellationToken cancellationToken = default)
    {
        Sent.Add((subscription.Id, reminder));
        return Task.CompletedTask;
    }
}
