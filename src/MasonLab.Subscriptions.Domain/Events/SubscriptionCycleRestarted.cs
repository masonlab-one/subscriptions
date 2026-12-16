using MasonLab.SharedKernel.Events;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>An Active subscription restarted its cycle, as on a paid upgrade.</summary>
/// <param name="SubscriptionId">The subscription.</param>
/// <param name="SubscriberId">Who holds it.</param>
/// <param name="CycleId">The new cycle.</param>
/// <param name="PeriodStart">The new period's start (UTC).</param>
/// <param name="PeriodEnd">The new period's end (UTC).</param>
public sealed record SubscriptionCycleRestarted(Guid SubscriptionId, string SubscriberId, int CycleId, DateTime PeriodStart, DateTime PeriodEnd) : IDomainEvent;
