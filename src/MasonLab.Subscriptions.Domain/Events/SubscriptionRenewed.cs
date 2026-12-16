using MasonLab.SharedKernel.Events;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>A subscription moved to its next period.</summary>
/// <param name="SubscriptionId">The subscription.</param>
/// <param name="SubscriberId">Who holds it.</param>
/// <param name="CycleId">The new cycle.</param>
/// <param name="PeriodStart">The new period's start (UTC).</param>
/// <param name="PeriodEnd">The new period's end (UTC).</param>
public sealed record SubscriptionRenewed(Guid SubscriptionId, string SubscriberId, int CycleId, DateTime PeriodStart, DateTime PeriodEnd) : IDomainEvent;
