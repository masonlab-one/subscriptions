using MasonLab.SharedKernel.Events;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>A scheduled cancellation was withdrawn.</summary>
/// <param name="SubscriptionId">The subscription.</param>
/// <param name="SubscriberId">Who holds it.</param>
public sealed record SubscriptionCancelUndone(Guid SubscriptionId, string SubscriberId) : IDomainEvent;
