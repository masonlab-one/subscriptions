using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;

/// <summary>A grant a plan gives every subscriber on it: a feature or a seat limit.</summary>
public sealed class PlanGrant
{
    /// <summary>The row's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The plan that grants it.</summary>
    public Guid PlanId { get; set; }

    /// <summary>Feature or seats.</summary>
    public EntitlementKind Kind { get; set; }

    /// <summary>The feature key; null for seats.</summary>
    public string? Key { get; set; }

    /// <summary>The seat count; null for a feature.</summary>
    public long? Amount { get; set; }

    /// <summary>The row as the resolver reads it.</summary>
    /// <returns>The grant.</returns>
    public EntitlementGrant ToGrant() => new(Kind, Key, Amount);

    /// <summary>A row for <paramref name="grant"/> on <paramref name="planId"/>.</summary>
    /// <param name="planId">The plan.</param>
    /// <param name="grant">What it grants.</param>
    /// <returns>The row to add.</returns>
    public static PlanGrant For(Guid planId, EntitlementGrant grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        return new PlanGrant { PlanId = planId, Kind = grant.Kind, Key = grant.Key, Amount = grant.Amount };
    }
}
