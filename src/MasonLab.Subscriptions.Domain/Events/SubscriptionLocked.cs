using MasonLab.SharedKernel.Events;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>A subscription was locked: grace ran out, a cancellation took effect, or its contract term ended.</summary>
/// <param name="SubscriptionId">The subscription.</param>
/// <param name="SubscriberId">Who holds it.</param>
/// <param name="PreviousState">The state it left.</param>
/// <param name="Reason">Why it locked.</param>
public sealed record SubscriptionLocked(Guid SubscriptionId, string SubscriberId, SubscriptionState PreviousState, LockReason Reason) : IDomainEvent;
