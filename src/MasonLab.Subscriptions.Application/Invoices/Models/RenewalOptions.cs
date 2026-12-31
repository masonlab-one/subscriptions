using MasonLab.Subscriptions.Domain.ValueObjects;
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

    /// <summary>
    /// Lines you add after the price's charge and before account credit: add-ons (<see cref="InvoiceLineKind.AddOn"/>),
    /// a coupon as a negative <see cref="InvoiceLineKind.Discount"/> line, or any other charge. They count in the total
    /// that decides, with <see cref="RenewalMode.WhenPaid"/>, whether the subscription waits for payment. Unused-time
    /// and account-credit lines are refused: account credit comes from <see cref="CreditBalance"/>.
    /// </summary>
    public IReadOnlyList<InvoiceLine> ExtraLines { get; init; } = [];

    /// <summary>The words on the invoice's lines; English by default.</summary>
    public InvoiceTexts Texts { get; init; } = InvoiceTexts.English;
}
