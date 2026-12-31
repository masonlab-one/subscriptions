using MasonLab.Subscriptions.Domain.Entities;

namespace MasonLab.Subscriptions.Application.Invoices.Models;

/// <summary>How the invoice for an immediate upgrade is made up.</summary>
/// <param name="DueDays">Days until the invoice falls due.</param>
public sealed record UpgradeInvoiceOptions(int DueDays)
{
    /// <summary>True when the current period's invoice is still open: it earns no unused-time credit.</summary>
    public bool CurrentPeriodUnpaid { get; init; }

    /// <summary>The subscriber's account credit to apply, in major units.</summary>
    public decimal CreditBalance { get; init; }

    /// <summary>
    /// What the current period's invoice was paid, when it differs from the current price (an introductory price). Units
    /// added since are counted from <see cref="AddedUnitsInvoices"/>.
    /// </summary>
    public decimal? PaidForCurrentPeriod { get; init; }

    /// <summary>
    /// The current period's invoices for added units (from <c>ManualBilling.InvoiceAddedUnits</c>). With
    /// <see cref="PaidForCurrentPeriod"/>, the paid ones add the unused time of their own dates to the credit. Without it
    /// they are not needed: the credit is worked out from the current price at the current units, which holds them.
    /// </summary>
    public IReadOnlyList<Invoice> AddedUnitsInvoices { get; init; } = [];

    /// <summary>
    /// The unused-time credit, in major units, when the caller works it out (several paid invoices, each over its own
    /// dates). It replaces the credit this library would work out; what the invoice cannot absorb is returned as
    /// <see cref="UpgradeInvoice.ExcessCredit"/>, to keep as account credit.
    /// </summary>
    public decimal? UnusedTimeCredit { get; init; }

    /// <summary>The words on the invoice's lines; English by default.</summary>
    public InvoiceTexts Texts { get; init; } = InvoiceTexts.English;
}
