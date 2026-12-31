namespace MasonLab.Subscriptions.Dashboard.Data.Models;

/// <summary>An invoice in a list. <paramref name="Status"/> is Open, Overdue, Paid or Void.</summary>
internal sealed record InvoiceRow(
    Guid Id,
    string SubscriberId,
    string? Name,
    Guid? SubscriptionId,
    string? Number,
    string Status,
    string? Provider,
    DateTime IssuedAt,
    DateTime DueAt,
    decimal Total,
    string Currency);
