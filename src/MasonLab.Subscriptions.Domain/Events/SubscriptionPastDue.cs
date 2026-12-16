using MasonLab.SharedKernel.Events;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>An Active subscription became PastDue: a renewal payment failed.</summary>
/// <param name="SubscriptionId">The subscription.</param>
/// <param name="SubscriberId">Who holds it.</param>
public sealed record SubscriptionPastDue(Guid SubscriptionId, string SubscriberId) : IDomainEvent;
