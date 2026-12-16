using MasonLab.SharedKernel.Events;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>A payment was disputed by the payer.</summary>
/// <param name="PaymentId">The payment.</param>
/// <param name="InvoiceId">The invoice it pays.</param>
/// <param name="SubscriberId">Who paid it.</param>
/// <param name="DisputedAt">When the dispute was opened (UTC).</param>
public sealed record PaymentDisputed(Guid PaymentId, Guid InvoiceId, string SubscriberId, DateTime DisputedAt) : IDomainEvent;
