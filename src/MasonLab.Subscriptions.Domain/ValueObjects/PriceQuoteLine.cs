namespace MasonLab.Subscriptions.Domain.ValueObjects;

/// <summary>One band's share of a quote: the units it billed at its unit amount.</summary>
/// <param name="FromUnits">The band's first unit.</param>
/// <param name="Units">The units billed in the band.</param>
/// <param name="UnitAmount">The band's unit amount.</param>
/// <param name="Amount">Units times unit amount.</param>
public sealed record PriceQuoteLine(int FromUnits, int Units, decimal UnitAmount, decimal Amount);
