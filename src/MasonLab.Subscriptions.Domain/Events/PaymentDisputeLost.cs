using MasonLab.SharedKernel.Events;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>The payer won a dispute over a payment: the money went back to them.</summary>
/// <param name="PaymentId">The payment.</param>
/// <param name="InvoiceId">The invoice it paid.</param>
/// <param name="SubscriberId">Who paid it.</param>
/// <param name="LostAt">When the dispute was settled (UTC).</param>
public sealed record PaymentDisputeLost(Guid PaymentId, Guid InvoiceId, string SubscriberId, DateTime LostAt) : IDomainEvent;
