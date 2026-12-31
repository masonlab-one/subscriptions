namespace MasonLab.Subscriptions.Dashboard.Data.Models;

/// <summary>
/// A subscription in the subscribers list. <c>Next</c> says what happens at period end (Renews, FirstPayment,
/// EndsNotBilled, EndsCanceled, ContractEnds, PaymentRetrying, LocksAt, NoAccess), and <c>NextAt</c> its date, if any.
/// </summary>
internal sealed record SubscriberRow(
    Guid Id,
    string SubscriberId,
    string? Name,
    string State,
    string Plan,
    string? Interval,
    string? Provider,
    DateTime PeriodEnd,
    string Next,
    DateTime? NextAt,
    decimal? Amount,
    string? Currency);
