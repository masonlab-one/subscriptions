namespace MasonLab.Subscriptions.Dashboard.Data.Models;

/// <summary>A payment in a list. <paramref name="Status"/> is Received, Disputed or DisputeLost.</summary>
internal sealed record PaymentRow(
    Guid Id,
    string SubscriberId,
    string? Name,
    string? InvoiceNumber,
    string Status,
    string Provider,
    string Reference,
    DateTime ReceivedAt,
    decimal Withheld,
    decimal Amount,
    string Currency);
