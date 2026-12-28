namespace MasonLab.Subscriptions.Application.Invoices.Models;

/// <summary>How the invoice for units added mid-period is made up.</summary>
/// <param name="DueDays">Days until the invoice falls due.</param>
public sealed record AddedUnitsOptions(int DueDays)
{
    /// <summary>
    /// True to hold the new units as soon as the invoice is issued; false (the default) to hold them once it is paid.
    /// </summary>
    public bool ApplyAtIssue { get; init; }

    /// <summary>The subscriber's account credit to apply, in major units.</summary>
    public decimal CreditBalance { get; init; }

    /// <summary>The words on the invoice's lines; English by default.</summary>
    public InvoiceTexts Texts { get; init; } = InvoiceTexts.English;
}
