using MasonLab.SharedKernel.Events;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>A subscription became Active from Incomplete, Trialing or Grace, starting a new cycle.</summary>
/// <param name="SubscriptionId">The subscription.</param>
/// <param name="SubscriberId">Who holds it.</param>
/// <param name="PreviousState">The state it left.</param>
/// <param name="CycleId">The new cycle.</param>
public sealed record SubscriptionActivated(Guid SubscriptionId, string SubscriberId, SubscriptionState PreviousState, int CycleId) : IDomainEvent;
