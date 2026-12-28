namespace MasonLab.Subscriptions.Application.Lifecycle.Models;

/// <summary>What the next renewal bills before account credit, unrounded.</summary>
/// <param name="Units">The units billed on a per-unit price; null otherwise.</param>
/// <param name="FullAmount">The price's full amount for those units.</param>
/// <param name="Amount">What the renewal bills: the full amount, or less with an introductory price.</param>
/// <param name="IntroPeriod">The introductory period it bills (1-based); null when it bills the full amount.</param>
/// <param name="IntroPeriods">How many introductory periods were granted; null when it bills the full amount.</param>
public sealed record RenewalQuote(int? Units, decimal FullAmount, decimal Amount, int? IntroPeriod, int? IntroPeriods)
{
    /// <summary>The introductory discount: the full amount less what the renewal bills.</summary>
    public decimal DiscountAmount => FullAmount - Amount;
}
