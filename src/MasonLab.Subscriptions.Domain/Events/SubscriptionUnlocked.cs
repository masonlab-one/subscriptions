using MasonLab.SharedKernel.Events;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>A Locked subscription became Active again, starting a new cycle.</summary>
/// <param name="SubscriptionId">The subscription.</param>
/// <param name="SubscriberId">Who holds it.</param>
/// <param name="CycleId">The new cycle.</param>
public sealed record SubscriptionUnlocked(Guid SubscriptionId, string SubscriberId, int CycleId) : IDomainEvent;
