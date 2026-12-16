using MasonLab.SharedKernel.Events;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>An invoice was paid.</summary>
/// <param name="InvoiceId">The invoice.</param>
/// <param name="SubscriberId">Who owes it.</param>
/// <param name="PaidAt">When it was paid (UTC).</param>
public sealed record InvoicePaid(Guid InvoiceId, string SubscriberId, DateTime PaidAt) : IDomainEvent;
