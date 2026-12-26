using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Hosting.Application.Models;

/// <summary>A stored webhook delivery as the inbox hands it out.</summary>
/// <param name="Id">The inbox row's id.</param>
/// <param name="Provider">The provider that sent it.</param>
/// <param name="Envelope">The verified event.</param>
/// <param name="ReceivedAt">When it arrived (UTC).</param>
/// <param name="Attempts">How many times processing finished, successfully or not.</param>
/// <param name="Outcome">Where processing stands.</param>
public sealed record WebhookInboxEntry(
    Guid Id,
    string Provider,
    PaymentWebhookEnvelope Envelope,
    DateTime ReceivedAt,
    int Attempts,
    WebhookOutcome Outcome)
{
    /// <summary>The last failure, if any.</summary>
    public string? Error { get; init; }

    /// <summary>When it was applied, ignored or given up on (UTC).</summary>
    public DateTime? ProcessedAt { get; init; }

    /// <summary>When a pending retry is due (UTC).</summary>
    public DateTime? NextAttemptAt { get; init; }
}
