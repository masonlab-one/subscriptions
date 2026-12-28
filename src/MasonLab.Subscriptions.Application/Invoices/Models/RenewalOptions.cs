using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Application.Invoices.Models;

/// <summary>How a renewal billed by hand is invoiced and when its period starts.</summary>
/// <param name="DueDays">Days until the invoice falls due, counted as <see cref="DueFrom"/> says.</param>
public sealed record RenewalOptions(int DueDays)
{
    /// <summary>When the next period starts; at once by default.</summary>
    public RenewalMode Mode { get; init; } = RenewalMode.AtOnce;

    /// <summary>What the due days count from; the issue date by default.</summary>
    public RenewalDueFrom DueFrom { get; init; } = RenewalDueFrom.IssuedAt;

    /// <summary>The subscriber's account credit to apply, in major units.</summary>
    public decimal CreditBalance { get; init; }

    /// <summary>The words on the invoice's lines; English by default.</summary>
    public InvoiceTexts Texts { get; init; } = InvoiceTexts.English;
}
