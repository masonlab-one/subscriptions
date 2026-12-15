using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Domain.ValueObjects;

/// <summary>
/// One line of an invoice. Amounts are in major units; credits are negative. <see cref="Amount"/> is net of
/// <see cref="DiscountAmount"/>.
/// </summary>
/// <param name="Kind">What it bills or credits.</param>
/// <param name="Description">What the subscriber reads.</param>
/// <param name="Quantity">Units billed (1 for a flat charge).</param>
/// <param name="UnitAmount">The amount per unit.</param>
/// <param name="Amount">The line's amount, after its discount.</param>
public sealed record InvoiceLine(InvoiceLineKind Kind, string Description, int Quantity, decimal UnitAmount, decimal Amount)
{
    /// <summary>What a discount took off the line.</summary>
    public decimal DiscountAmount { get; init; }

    /// <summary>The discount's name, shown beside it.</summary>
    public string? DiscountLabel { get; init; }

    /// <summary>The introductory period this line bills (1-based), when it bills one.</summary>
    public int? IntroPeriod { get; init; }

    /// <summary>The introductory periods in all, when it bills one.</summary>
    public int? IntroPeriods { get; init; }
}
