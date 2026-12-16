using MasonLab.SharedKernel.Events;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>A dispute was settled in your favour; the payment counts as received again.</summary>
/// <param name="PaymentId">The payment.</param>
/// <param name="InvoiceId">The invoice it pays.</param>
/// <param name="SubscriberId">Who paid it.</param>
public sealed record PaymentDisputeCleared(Guid PaymentId, Guid InvoiceId, string SubscriberId) : IDomainEvent;
