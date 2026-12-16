using MasonLab.SharedKernel.Events;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>An invoice was voided: it will never be paid.</summary>
/// <param name="InvoiceId">The invoice.</param>
/// <param name="SubscriberId">Who owes it.</param>
public sealed record InvoiceVoided(Guid InvoiceId, string SubscriberId) : IDomainEvent;
