namespace MasonLab.Subscriptions.Dashboard.Data.Models;

/// <summary>One subscription, with its invoices and their payments.</summary>
internal sealed record SubscriberDetail(
    SubscriberRow Subscription,
    int? Units,
    DateTime PeriodStart,
    string Access,
    bool CancelAtPeriodEnd,
    DateTime? ContractTermEnd,
    string? ProviderCustomerId,
    string? ProviderSubscriptionId,
    DateTime? ProviderModifiedAt,
    IReadOnlyList<InvoiceRow> Invoices,
    IReadOnlyList<PaymentRow> Payments);
