namespace MasonLab.Subscriptions.Application.Invoices.Models;

/// <summary>How the invoice for a subscription's first paid period is made up.</summary>
/// <param name="DueDays">Days until the invoice falls due.</param>
public sealed record FirstPeriodOptions(int DueDays)
{
    /// <summary>The subscriber's account credit to apply, in major units.</summary>
    public decimal CreditBalance { get; init; }

    /// <summary>The words on the invoice's lines; English by default.</summary>
    public InvoiceTexts Texts { get; init; } = InvoiceTexts.English;
}
