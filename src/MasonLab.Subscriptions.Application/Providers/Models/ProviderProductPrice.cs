namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>One live price of a provider's product.</summary>
/// <param name="Currency">The ISO 4217 currency, upper case; empty when the provider names none.</param>
/// <param name="AmountMinor">
/// The fixed amount in minor units, or the amount per seat for a per-seat price with one band; null for a price with
/// no single amount.
/// </param>
public sealed record ProviderProductPrice(string Currency, long? AmountMinor)
{
    /// <summary>The bands of a per-seat price, lowest first; empty for any other price.</summary>
    public IReadOnlyList<ProviderSeatTier> SeatTiers { get; init; } = [];

    /// <summary>
    /// True when each seat is charged at its own band's amount (graduated), false when every seat is charged at the
    /// amount of the band the seat count falls in (volume).
    /// </summary>
    public bool GraduatedSeatTiers { get; init; }
}
