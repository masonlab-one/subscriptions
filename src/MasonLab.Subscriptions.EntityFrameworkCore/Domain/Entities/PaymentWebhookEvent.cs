using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;

/// <summary>
/// A webhook delivery kept as received, unique per provider and event id, so a redelivery is recognised and an event can
/// be processed again after a failure.
/// </summary>
public sealed class PaymentWebhookEvent
{
    /// <summary>The row's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The provider that sent it.</summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>The provider's event id.</summary>
    public string ProviderEventId { get; set; } = string.Empty;

    /// <summary>The provider's event type.</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>The verified JSON body.</summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>When it arrived (UTC).</summary>
    public DateTime ReceivedAt { get; set; }

    /// <summary>When it was applied (UTC); null while pending or failed.</summary>
    public DateTime? ProcessedAt { get; set; }

    /// <summary>How many times processing was tried.</summary>
    public int Attempts { get; set; }

    /// <summary>The last failure, if any.</summary>
    public string? Error { get; set; }

    /// <summary>Where processing stands.</summary>
    public WebhookOutcome Outcome { get; set; }

    /// <summary>Until when (UTC) a worker holds it; null when nobody does. A worker that dies leaves it to lapse.</summary>
    public DateTime? ClaimedUntil { get; set; }

    /// <summary>When (UTC) a pending delivery may be tried again; null to try at once.</summary>
    public DateTime? NextAttemptAt { get; set; }
}
