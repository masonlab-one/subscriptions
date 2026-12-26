namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>One band of a provider's per-seat price.</summary>
/// <param name="MinSeats">The first seat count the band covers.</param>
/// <param name="MaxSeats">The last seat count it covers, or null when it has no top.</param>
/// <param name="AmountPerSeatMinor">The amount per seat in minor units.</param>
public sealed record ProviderSeatTier(int MinSeats, int? MaxSeats, long AmountPerSeatMinor);
