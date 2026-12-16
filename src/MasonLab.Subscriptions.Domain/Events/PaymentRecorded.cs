using MasonLab.SharedKernel.Events;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>A payment was recorded against an invoice.</summary>
/// <param name="PaymentId">The payment.</param>
/// <param name="InvoiceId">The invoice it pays.</param>
/// <param name="SubscriberId">Who paid it.</param>
/// <param name="Amount">The amount received.</param>
/// <param name="Currency">The ISO 4217 currency.</param>
public sealed record PaymentRecorded(Guid PaymentId, Guid InvoiceId, string SubscriberId, decimal Amount, string Currency) : IDomainEvent;
