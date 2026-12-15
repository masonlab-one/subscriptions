using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;

/// <summary>An operator's override for one subscriber: an extra feature or seats, optionally expiring.</summary>
public sealed class SubscriberOverride
{
    /// <summary>The row's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The subscriber it applies to.</summary>
    public string SubscriberId { get; set; } = string.Empty;

    /// <summary>Feature or seats.</summary>
    public EntitlementKind Kind { get; set; }

    /// <summary>The feature key; null for seats.</summary>
    public string? Key { get; set; }

    /// <summary>The extra seats; null for a feature.</summary>
    public long? Amount { get; set; }

    /// <summary>When it lapses (UTC); null for never.</summary>
    public DateTime? ExpiresAt { get; set; }

    /// <summary>Why it was granted, for the next person who reads it.</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>When it was granted (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>The row as the resolver reads it.</summary>
    /// <returns>The grant, with its expiry.</returns>
    public EntitlementGrant ToGrant() => new(Kind, Key, Amount) { ExpiresAt = ExpiresAt };
}
