namespace MasonLab.Subscriptions.Dashboard.Data.Models;

/// <summary>A received provider event.</summary>
internal sealed record WebhookRow(
    Guid Id,
    string Provider,
    string EventType,
    string ProviderEventId,
    string Outcome,
    string? Error,
    int Attempts,
    DateTime? NextAttemptAt,
    DateTime ReceivedAt);
