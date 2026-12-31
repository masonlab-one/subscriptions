namespace MasonLab.Subscriptions.Dashboard.Data.Models;

/// <summary>A received provider event with its body, as the provider sent it.</summary>
internal sealed record WebhookDetail(WebhookRow Event, string Payload, DateTime? ProcessedAt);
