using MasonLab.SharedKernel.Entities.Extensions;
using MasonLab.SharedKernel.Entities.Models;
using MasonLab.Subscriptions.Domain.Events;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Domain.Entities;

/// <summary>
/// An invoice: what a subscriber owes for a period, in one currency, never below zero. Issued open and unnumbered;
/// number it with <see cref="AssignNumber"/> as it is saved, then it is paid or voided once.
/// </summary>
public sealed class Invoice : AggregateEntity
{
    private List<InvoiceLine> _lines = [];

    private Invoice(string subscriberId, string currency)
    {
        SubscriberId = subscriberId;
        Currency = currency;
    }

    /// <summary>Who owes it.</summary>
    public string SubscriberId { get; private set; }

    /// <summary>The subscription it bills, or null for a one-off purchase.</summary>
    public Guid? SubscriptionId { get; private set; }

    /// <summary>The invoice number, or null until <see cref="AssignNumber"/>.</summary>
    public string? Number { get; private set; }

    /// <summary>Open, paid or void.</summary>
    public InvoiceStatus Status { get; private set; }

    /// <summary>The ISO 4217 currency, upper case.</summary>
    public string Currency { get; private set; }

    /// <summary>The lines' sum, rounded to the currency's minor units, never below zero.</summary>
    public decimal Total { get; private set; }

    /// <summary>When it was issued (UTC).</summary>
    public DateTime IssuedAt { get; private set; }

    /// <summary>When it falls due (UTC); the overdue clock counts from here.</summary>
    public DateTime DueAt { get; private set; }

    /// <summary>When it was paid (UTC), or null.</summary>
    public DateTime? PaidAt { get; private set; }

    /// <summary>The start of the period it bills (UTC).</summary>
    public DateTime PeriodStart { get; private set; }

    /// <summary>The end of the period it bills (UTC).</summary>
    public DateTime PeriodEnd { get; private set; }

    /// <summary>The longest money-back window of what it bills, in days.</summary>
    public int MoneyBackDays { get; private set; }

    /// <summary>What it bills and credits.</summary>
    public IReadOnlyList<InvoiceLine> Lines => _lines;

    /// <summary>Issues an open, unnumbered invoice for <paramref name="lines"/>.</summary>
    /// <param name="subscriberId">Who owes it.</param>
    /// <param name="subscriptionId">The subscription it bills, or null for a one-off purchase.</param>
    /// <param name="currency">The ISO 4217 currency.</param>
    /// <param name="lines">At least one line.</param>
    /// <param name="issuedAt">When it is issued (UTC).</param>
    /// <param name="dueAt">When it falls due (UTC), not before it is issued.</param>
    /// <param name="periodStart">The start of the period billed.</param>
    /// <param name="periodEnd">The end of the period billed, not before its start.</param>
    /// <param name="moneyBackDays">The money-back window of what it bills, in days.</param>
    /// <param name="id">Its id; a new time-ordered (version 7) one when null.</param>
    /// <returns>The invoice, or the input refused.</returns>
    public static Result<Invoice> Issue(
        string subscriberId,
        Guid? subscriptionId,
        string currency,
        IEnumerable<InvoiceLine> lines,
        DateTime issuedAt,
        DateTime dueAt,
        DateTime periodStart,
        DateTime periodEnd,
        int moneyBackDays = 0,
        Guid? id = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var items = lines.ToList();
        var refused = Check(subscriberId, currency, items, issuedAt, dueAt, periodStart, periodEnd, moneyBackDays);
        if (refused is not null)
        {
            return Result.Failure<Invoice>(refused);
        }

        var code = currency.ToUpperInvariant();
        var invoice = new Invoice(subscriberId, code)
        {
            SubscriptionId = subscriptionId,
            Status = InvoiceStatus.Open,
            Total = CurrencyMinorUnits.Round(Math.Max(0m, items.Sum(line => line.Amount)), code),
            IssuedAt = issuedAt,
            DueAt = dueAt,
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            MoneyBackDays = moneyBackDays,
            _lines = items,
        };
        return Result.Success(invoice.WithId(id));
    }

    /// <summary>Numbers the invoice, once (see <c>InvoiceNumber</c>).</summary>
    /// <param name="number">The number drawn for it.</param>
    /// <returns>Null on success, else the refusal.</returns>
    public SubscriptionError? AssignNumber(string number)
    {
        if (string.IsNullOrWhiteSpace(number))
        {
            return SubscriptionError.Validation("An invoice number cannot be empty.", nameof(number));
        }

        if (Number is not null)
        {
            return SubscriptionError.Conflict($"Invoice {Id} is already numbered {Number}.");
        }

        Number = number;
        RaiseDomainEvent(new InvoiceIssued(Id, SubscriberId, number));
        return null;
    }

    /// <summary>Open to Paid at <paramref name="at"/>.</summary>
    /// <param name="at">When it was paid (UTC).</param>
    /// <returns>Null on success, else the refusal.</returns>
    public SubscriptionError? MarkPaid(DateTime at)
    {
        if (RequireOpen(InvoiceStatus.Paid) is { } refused)
        {
            return refused;
        }

        Status = InvoiceStatus.Paid;
        PaidAt = at;
        RaiseDomainEvent(new InvoicePaid(Id, SubscriberId, at));
        return null;
    }

    /// <summary>Open to Void: it will never be paid.</summary>
    /// <returns>Null on success, else the refusal.</returns>
    public SubscriptionError? Void()
    {
        if (RequireOpen(InvoiceStatus.Void) is { } refused)
        {
            return refused;
        }

        Status = InvoiceStatus.Void;
        RaiseDomainEvent(new InvoiceVoided(Id, SubscriberId));
        return null;
    }

    private SubscriptionError? RequireOpen(InvoiceStatus to) =>
        Status == InvoiceStatus.Open
            ? null
            : SubscriptionError.Conflict($"Invoice {Number ?? Id.ToString()} cannot move from {Status} to {to}.");

    private static SubscriptionError? Check(string subscriberId, string currency, List<InvoiceLine> items, DateTime issuedAt, DateTime dueAt, DateTime periodStart, DateTime periodEnd, int moneyBackDays)
    {
        if (string.IsNullOrWhiteSpace(subscriberId))
        {
            return SubscriptionError.Validation("An invoice names its subscriber.", nameof(subscriberId));
        }
        if (currency is not { Length: 3 } || !currency.All(char.IsAsciiLetter))
        {
            return SubscriptionError.Validation("The currency is a three-letter ISO 4217 code.", nameof(currency));
        }
        if (items.Count == 0)
        {
            return SubscriptionError.Validation("An invoice has at least one line.", nameof(items));
        }
        if (dueAt < issuedAt)
        {
            return SubscriptionError.Validation("An invoice cannot fall due before it is issued.", nameof(dueAt));
        }
        if (periodEnd < periodStart)
        {
            return SubscriptionError.Validation("The billed period ends before it starts.", nameof(periodEnd));
        }
        if (moneyBackDays < 0)
        {
            return SubscriptionError.Validation("The money-back window cannot be negative.", nameof(moneyBackDays));
        }

        return null;
    }
}
