using MasonLab.SharedKernel.Events;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>A subscription was ended at once, for example when its subscriber was removed.</summary>
/// <param name="SubscriptionId">The subscription.</param>
/// <param name="SubscriberId">Who holds it.</param>
/// <param name="PreviousState">The state it left.</param>
public sealed record SubscriptionEnded(Guid SubscriptionId, string SubscriberId, SubscriptionState PreviousState) : IDomainEvent;
