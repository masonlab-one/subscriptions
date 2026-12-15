namespace MasonLab.Subscriptions.Domain.ValueObjects;

/// <summary>
/// One band of a per-unit price: from <see cref="FromUnits"/> (counted over the whole quantity) each unit costs
/// <see cref="UnitAmount"/>, until the next band starts.
/// </summary>
/// <param name="FromUnits">The first unit the band prices; the first band starts right after the included units.</param>
/// <param name="UnitAmount">What each unit in the band costs.</param>
public sealed record PriceBand(int FromUnits, decimal UnitAmount);
