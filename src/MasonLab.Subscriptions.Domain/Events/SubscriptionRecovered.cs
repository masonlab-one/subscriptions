using MasonLab.SharedKernel.Events;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>A PastDue subscription became Active again: the retried payment succeeded.</summary>
/// <param name="SubscriptionId">The subscription.</param>
/// <param name="SubscriberId">Who holds it.</param>
public sealed record SubscriptionRecovered(Guid SubscriptionId, string SubscriberId) : IDomainEvent;
