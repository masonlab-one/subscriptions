using MasonLab.SharedKernel.Events;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>A subscription moved to another plan or price.</summary>
/// <param name="SubscriptionId">The subscription.</param>
/// <param name="SubscriberId">Who holds it.</param>
/// <param name="PreviousPlanId">The plan it left.</param>
/// <param name="PlanId">The plan it moved to.</param>
/// <param name="PreviousPriceId">The price it left.</param>
/// <param name="PriceId">The price it moved to.</param>
public sealed record SubscriptionPlanChanged(Guid SubscriptionId, string SubscriberId, Guid PreviousPlanId, Guid PlanId, Guid? PreviousPriceId, Guid? PriceId) : IDomainEvent;
