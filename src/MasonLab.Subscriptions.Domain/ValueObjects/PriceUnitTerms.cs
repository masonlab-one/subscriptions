using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Domain.ValueObjects;

/// <summary>
/// A per-unit price's terms: the units the base amount includes, the quantity allowed, and either one unit amount or bands
/// (each from a unit number, applied as <see cref="BandMode"/> says).
/// </summary>
/// <param name="UnitAmount">Each unit's amount beyond the included ones; null when the price has bands.</param>
/// <param name="IncludedUnits">The units the base amount covers.</param>
/// <param name="MinUnits">The fewest units a subscription holds; null for one.</param>
/// <param name="MaxUnits">The most units a subscription holds; null for no limit.</param>
/// <param name="BandMode">How the bands apply; set exactly when there are bands.</param>
/// <param name="Bands">The bands, from the first unit beyond the included ones; empty for one unit amount.</param>
public sealed record PriceUnitTerms(
    decimal? UnitAmount,
    int IncludedUnits,
    int? MinUnits,
    int? MaxUnits,
    PriceBandMode? BandMode,
    IReadOnlyList<PriceBand> Bands);
