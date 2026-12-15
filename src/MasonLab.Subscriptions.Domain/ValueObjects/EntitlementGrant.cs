using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Domain.ValueObjects;

/// <summary>
/// One thing a plan, an add-on or an override grants. Create it with <see cref="Feature"/> or <see cref="Seats"/>; on an
/// override, set <see cref="ExpiresAt"/> for a grant that lapses.
/// </summary>
/// <param name="Kind">What the grant gives.</param>
/// <param name="Key">The feature key; null for seats.</param>
/// <param name="Amount">For seats: the seat limit on a plan, the extra seats on an add-on or override. Null for a feature.</param>
public sealed record EntitlementGrant(EntitlementKind Kind, string? Key, long? Amount)
{
    /// <summary>When an override's grant lapses; null for one that does not. Plans and add-ons ignore it.</summary>
    public DateTime? ExpiresAt { get; init; }

    /// <summary>A feature, by key.</summary>
    public static EntitlementGrant Feature(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return new(EntitlementKind.Feature, key, null);
    }

    /// <summary>A seat limit (plan) or extra seats (add-on, override).</summary>
    public static EntitlementGrant Seats(int seats)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(seats);
        return new(EntitlementKind.Seats, null, seats);
    }


    /// <summary>True when the grant is in force at <paramref name="now"/>: it has no expiry, or expires later.</summary>
    public bool IsActive(DateTime now) => ExpiresAt is not { } expiresAt || expiresAt > now;
}
