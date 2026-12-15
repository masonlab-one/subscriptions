using MasonLab.Subscriptions.Application.Entitlements.Models;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Application.Entitlements.Services;

/// <summary>
/// A subscriber's effective entitlements, without I/O: the plan's grants with the seat limit its price sets, each held
/// add-on's contributions, then every unexpired override on top.
/// </summary>
public static class EntitlementResolver
{
    /// <summary>Resolves the entitlement set at <paramref name="now"/>.</summary>
    /// <param name="plan">What the plan grants: features, a seat limit.</param>
    /// <param name="overrides">Operator overrides: features, extra seats; expired ones are ignored.</param>
    /// <param name="now">The instant overrides are judged at.</param>
    /// <param name="addOns">What held add-ons add: features, extra seats.</param>
    /// <param name="scales">The limits the price in force sets (a step's quantity, a per-unit price's units); only seats are read.</param>
    /// <param name="baseline">Features every subscriber has, whatever the plan.</param>
    public static EntitlementSet Resolve(
        IEnumerable<EntitlementGrant> plan,
        IEnumerable<EntitlementGrant> overrides,
        DateTime now,
        IEnumerable<EntitlementGrant>? addOns = null,
        IEnumerable<PlanScale>? scales = null,
        IEnumerable<string>? baseline = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(overrides);
        var rows = plan.ToList();
        var grants = overrides.Where(o => o.IsActive(now)).ToList();
        var extras = addOns?.ToList() ?? [];
        var scaled = scales?.ToList() ?? [];

        var features = (baseline ?? [])
            .Concat(rows.Concat(extras).Concat(grants).Where(g => g.Kind == EntitlementKind.Feature && g.Key is not null).Select(g => g.Key!))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        return new EntitlementSet(false, features, SeatLimit(rows, grants, extras, scaled));
    }

    /// <summary>One for every override and one more for every one expired, so the count only ever rises: part of a cache key.</summary>
    public static int OverrideVersion(IReadOnlyCollection<EntitlementGrant> overrides, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(overrides);
        return overrides.Count + overrides.Count(o => !o.IsActive(now));
    }

    /// <summary>The next instant an override lapses, which ends any cached copy of the entitlements; null when none will.</summary>
    public static DateTime? NextExpiry(IEnumerable<EntitlementGrant> overrides, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(overrides);
        return overrides.Where(o => o.ExpiresAt > now).Min(o => o.ExpiresAt);
    }

    // No seat grant means no limit; seats bought (a step or units) replace the plan's; extra seats, an add-on's or an
    // override's, only ever add to a limit the plan sets.
    private static int? SeatLimit(
        List<EntitlementGrant> rows, List<EntitlementGrant> grants, List<EntitlementGrant> extras, List<PlanScale> scales)
    {
        var bought = scales.Where(s => s.Key == PlanScale.SeatsKey && s.Limit is not null).Select(s => Seats(s.Limit!.Value)).ToList();
        var limits = bought.Count > 0
            ? bought
            : rows.Where(r => r.Kind == EntitlementKind.Seats && r.Amount is not null).Select(r => Seats(r.Amount!.Value)).ToList();
        if (limits.Count == 0)
        {
            return null;
        }

        long total = limits.Max()
            + extras.Where(a => a.Kind == EntitlementKind.Seats).Sum(a => a.Amount ?? 0)
            + grants.Where(g => g.Kind == EntitlementKind.Seats).Sum(g => g.Amount ?? 0);
        return Seats(total);
    }

    private static int Seats(long count) => (int)Math.Min(count, int.MaxValue);
}
