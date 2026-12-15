using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Application.Billing.Services;

/// <summary>
/// Billing period arithmetic: a period ends a whole number of intervals after the cycle's anchor, clamped to a short
/// month's last day, so a cycle anchored on 31 January ends on 28 (or 29) February, then 31 March.
/// </summary>
public static class BillingPeriods
{
    /// <summary>
    /// How far two instants of one period boundary may differ and still be the same boundary: a provider keeps
    /// milliseconds where a database keeps microseconds, so a boundary read back from either side drifts below this.
    /// </summary>
    public static readonly TimeSpan SameBoundaryTolerance = TimeSpan.FromSeconds(1);

    /// <summary>True when <paramref name="instant"/> is a later boundary than <paramref name="than"/>, beyond the tolerance.</summary>
    public static bool IsLater(DateTime instant, DateTime than) => instant - than > SameBoundaryTolerance;

    /// <summary>True when two instants name the same period boundary, within the tolerance.</summary>
    public static bool IsSameBoundary(DateTime first, DateTime second) => (first - second).Duration() <= SameBoundaryTolerance;

    /// <summary>The end of a cycle that starts, and is anchored, at <paramref name="start"/>.</summary>
    public static DateTime End(DateTime start, BillingInterval interval) => End(start, start, interval);

    /// <summary>
    /// The end of the period from <paramref name="start"/>, counted from <paramref name="anchor"/> so a clamped
    /// month-end does not keep the shorter day; off the anchor's grid (or with none) it counts from the start.
    /// </summary>
    public static DateTime End(DateTime? anchor, DateTime start, BillingInterval interval)
    {
        var basis = anchor is { } anchored && anchored <= start ? anchored : start;
        var offset = MonthsBetween(basis, start);
        if (!IsSameBoundary(basis.AddMonths(offset), start))
        {
            (basis, offset) = (start, 0);
        }

        return basis.AddMonths(offset + Price.MonthsIn(interval));
    }

    private static int MonthsBetween(DateTime from, DateTime to) => ((to.Year - from.Year) * 12) + to.Month - from.Month;
}
