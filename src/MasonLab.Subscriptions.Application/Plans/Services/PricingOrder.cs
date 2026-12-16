using MasonLab.Subscriptions.Domain.Entities;

namespace MasonLab.Subscriptions.Application.Plans.Services;

/// <summary>The order plans are shown in on a pricing page and in reports: by position, then name, then id.</summary>
public static class PricingOrder
{
    /// <summary>
    /// <paramref name="plans"/> by <see cref="Plan.Position"/>, then by name (ordinal, so every culture agrees), then by
    /// id, so the order never changes between calls.
    /// </summary>
    /// <param name="plans">The plans to order.</param>
    /// <returns>The plans in display order.</returns>
    public static IReadOnlyList<Plan> Of(IEnumerable<Plan> plans)
    {
        ArgumentNullException.ThrowIfNull(plans);
        return [.. plans.OrderBy(p => p.Position).ThenBy(p => p.Name, StringComparer.Ordinal).ThenBy(p => p.Id)];
    }
}
