using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;

/// <summary>
/// One line of a plan's pricing card: what the plan includes, leaves out or limits, with an optional tooltip and the
/// entitlement it describes in a comparison table. Display copy only; what a subscriber may use comes from
/// <see cref="PlanGrant"/>.
/// </summary>
public sealed class PlanFeatureLine
{
    /// <summary>The longest <see cref="Text"/>.</summary>
    public const int MaxTextLength = 200;

    /// <summary>The longest <see cref="Tooltip"/>.</summary>
    public const int MaxTooltipLength = 500;

    /// <summary>The longest <see cref="EntitlementKey"/>.</summary>
    public const int MaxEntitlementKeyLength = 128;

    /// <summary>The row's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The plan whose card shows it.</summary>
    public Guid PlanId { get; set; }

    /// <summary>Its place on the card, first at 0.</summary>
    public int Position { get; set; }

    /// <summary>Included, excluded or limited.</summary>
    public PlanLineKind Kind { get; set; }

    /// <summary>The line as shown.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>More detail on hover; null for none.</summary>
    public string? Tooltip { get; set; }

    /// <summary>The feature key, or <c>seats</c>, the line stands for in a comparison table; null for free copy.</summary>
    public string? EntitlementKey { get; set; }
}
