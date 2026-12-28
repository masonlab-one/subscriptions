using MasonLab.SharedKernel.Entities.Extensions;
using MasonLab.SharedKernel.Entities.Models;
using MasonLab.Subscriptions.Domain.Events;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Domain.Entities;

/// <summary>
/// A payment received against an invoice: by a provider (its order id as the reference) or recorded by hand (a bank
/// transfer, wallet or cash receipt). <see cref="NormalizedReference"/> is what a unique index should cover, so one
/// receipt is never recorded twice.
/// </summary>
public sealed class Payment : AggregateEntity
{
    private Payment(Guid invoiceId, string subscriberId, string provider, string method, string currency, string reference)
    {
        InvoiceId = invoiceId;
        SubscriberId = subscriberId;
        Provider = provider;
        Method = method;
        Currency = currency;
        Reference = reference;
        NormalizedReference = Normalize(reference);
    }

    /// <summary>The longest reference accepted.</summary>
    public const int MaxReferenceLength = 128;

    /// <summary>The invoice it pays.</summary>
    public Guid InvoiceId { get; private set; }

    /// <summary>Who paid.</summary>
    public string SubscriberId { get; private set; }

    /// <summary>The provider that collected it (see <see cref="PaymentProviders"/>).</summary>
    public string Provider { get; private set; }

    /// <summary>How it was paid, in your own words (card, bank transfer, cash, wallet).</summary>
    public string Method { get; private set; }

    /// <summary>The amount received, in major units.</summary>
    public decimal Amount { get; private set; }

    /// <summary>The ISO 4217 currency, upper case.</summary>
    public string Currency { get; private set; }

    /// <summary>The provider's order id, or the transfer or receipt reference recorded by hand.</summary>
    public string Reference { get; private set; }

    /// <summary>The reference trimmed and upper-cased, for a unique index per provider.</summary>
    public string NormalizedReference { get; private set; }

    /// <summary>Tax the payer withheld at source and paid on your behalf, in major units.</summary>
    public decimal WithheldAmount { get; private set; }

    /// <summary>When it was received (UTC).</summary>
    public DateTime ReceivedAt { get; private set; }

    /// <summary>Received or disputed.</summary>
    public PaymentStatus Status { get; private set; }

    /// <summary>When the payer disputed it (UTC), or null.</summary>
    public DateTime? DisputedAt { get; private set; }

    /// <summary>Records a payment of <paramref name="amount"/> against <paramref name="invoice"/>.</summary>
    /// <param name="invoice">The invoice paid; its subscriber and currency carry over.</param>
    /// <param name="provider">The provider that collected it.</param>
    /// <param name="method">How it was paid.</param>
    /// <param name="amount">The amount received: positive, or zero for a provider's order that a discount covered in full.</param>
    /// <param name="reference">The provider's order id or your receipt reference.</param>
    /// <param name="receivedAt">When it was received (UTC).</param>
    /// <param name="withheldAmount">Tax withheld at source, if any.</param>
    /// <param name="id">Its id; a new time-ordered (version 7) one when null.</param>
    /// <returns>The payment, or the input refused.</returns>
    public static Result<Payment> Record(
        Invoice invoice,
        string provider,
        string method,
        decimal amount,
        string reference,
        DateTime receivedAt,
        decimal withheldAmount = 0m,
        Guid? id = null)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var refused = Check(provider, method, amount, reference, withheldAmount);
        if (refused is not null)
        {
            return Result.Failure<Payment>(refused);
        }

        var payment = new Payment(invoice.Id, invoice.SubscriberId, provider, method.Trim(), invoice.Currency, reference.Trim())
        {
            Amount = amount,
            WithheldAmount = withheldAmount,
            ReceivedAt = receivedAt,
            Status = PaymentStatus.Received,
        };
        payment = payment.WithId(id);
        payment.RaiseDomainEvent(new PaymentRecorded(payment.Id, invoice.Id, payment.SubscriberId, amount, payment.Currency));
        return Result.Success(payment);
    }

    /// <summary>The reference as the unique index compares it: trimmed and upper case.</summary>
    /// <param name="reference">A reference.</param>
    /// <returns>Its normalized form.</returns>
    public static string Normalize(string reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return reference.Trim().ToUpperInvariant();
    }

    /// <summary>Received to Disputed at <paramref name="at"/>.</summary>
    /// <param name="at">When the dispute was opened (UTC).</param>
    /// <returns>Null on success, else the refusal.</returns>
    public SubscriptionError? MarkDisputed(DateTime at)
    {
        if (Status == PaymentStatus.Disputed)
        {
            return SubscriptionError.Conflict($"Payment {Id} is already disputed.");
        }

        Status = PaymentStatus.Disputed;
        DisputedAt = at;
        RaiseDomainEvent(new PaymentDisputed(Id, InvoiceId, SubscriberId, at));
        return null;
    }

    /// <summary>Disputed back to Received: the dispute was settled in your favour.</summary>
    /// <returns>Null on success, else the refusal.</returns>
    public SubscriptionError? ClearDispute()
    {
        if (Status != PaymentStatus.Disputed)
        {
            return SubscriptionError.Conflict($"Payment {Id} is not disputed.");
        }

        Status = PaymentStatus.Received;
        DisputedAt = null;
        RaiseDomainEvent(new PaymentDisputeCleared(Id, InvoiceId, SubscriberId));
        return null;
    }

    /// <summary>
    /// Received or Disputed to DisputeLost: the payer won the dispute. A dispute reported only when it is settled is
    /// opened and lost in one step.
    /// </summary>
    /// <param name="at">When the dispute was settled (UTC).</param>
    /// <returns>Null on success, else the refusal.</returns>
    public SubscriptionError? MarkDisputeLost(DateTime at)
    {
        if (Status == PaymentStatus.DisputeLost)
        {
            return SubscriptionError.Conflict($"Payment {Id} already lost its dispute.");
        }

        Status = PaymentStatus.DisputeLost;
        DisputedAt ??= at;
        RaiseDomainEvent(new PaymentDisputeLost(Id, InvoiceId, SubscriberId, at));
        return null;
    }

    private static SubscriptionError? Check(string provider, string method, decimal amount, string reference, decimal withheldAmount)
    {
        if (!PaymentProviders.IsValidName(provider))
        {
            return SubscriptionError.Validation("The provider is a payment provider name.", nameof(provider));
        }
        if (string.IsNullOrWhiteSpace(method))
        {
            return SubscriptionError.Validation("Say how it was paid.", nameof(method));
        }
        // Zero only for a provider's order that a discount covered in full: its order id still marks the order as recorded.
        if (amount < 0m || (amount == 0m && string.Equals(provider, PaymentProviders.Manual, StringComparison.OrdinalIgnoreCase)))
        {
            return SubscriptionError.Validation("A payment's amount is positive (zero only for a provider's fully discounted order).", nameof(amount));
        }
        if (withheldAmount < 0m)
        {
            return SubscriptionError.Validation("Withheld tax cannot be negative.", nameof(withheldAmount));
        }
        if (string.IsNullOrWhiteSpace(reference) || reference.Trim().Length > MaxReferenceLength)
        {
            return SubscriptionError.Validation($"A payment reference is 1 to {MaxReferenceLength} characters.", nameof(reference));
        }

        return null;
    }
}
