namespace MasonLab.Subscriptions.Domain.ValueObjects;

/// <summary>What a price bills for one period at a quantity: the base amount, each band's share, and the total.</summary>
/// <param name="Quantity">The units quoted.</param>
/// <param name="BaseAmount">The price's base amount.</param>
/// <param name="Lines">Each band's share; empty for a flat price.</param>
/// <param name="Amount">The total, unrounded.</param>
public sealed record PriceQuote(int Quantity, decimal BaseAmount, IReadOnlyList<PriceQuoteLine> Lines, decimal Amount);
