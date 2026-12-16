using MasonLab.SharedKernel.Events;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>A subscription entered Grace.</summary>
/// <param name="SubscriptionId">The subscription.</param>
/// <param name="SubscriberId">Who holds it.</param>
/// <param name="PreviousState">The state it left.</param>
/// <param name="GraceEndsAt">When grace ends (UTC).</param>
public sealed record SubscriptionGraceEntered(Guid SubscriptionId, string SubscriberId, SubscriptionState PreviousState, DateTime GraceEndsAt) : IDomainEvent;
