using MasonLab.SharedKernel.Events;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>A subscription was set to cancel at the end of its period.</summary>
/// <param name="SubscriptionId">The subscription.</param>
/// <param name="SubscriberId">Who holds it.</param>
/// <param name="PeriodEnd">When it ends (UTC).</param>
public sealed record SubscriptionCancelScheduled(Guid SubscriptionId, string SubscriberId, DateTime PeriodEnd) : IDomainEvent;
