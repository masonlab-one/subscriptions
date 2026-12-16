using MasonLab.SharedKernel.Events;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>An invoice was numbered: it is issued and can be sent.</summary>
/// <param name="InvoiceId">The invoice.</param>
/// <param name="SubscriberId">Who owes it.</param>
/// <param name="Number">Its number.</param>
public sealed record InvoiceIssued(Guid InvoiceId, string SubscriberId, string Number) : IDomainEvent;
