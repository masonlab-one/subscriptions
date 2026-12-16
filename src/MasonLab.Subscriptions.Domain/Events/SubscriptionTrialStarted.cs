using MasonLab.SharedKernel.Events;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>A subscription started its trial.</summary>
/// <param name="SubscriptionId">The subscription.</param>
/// <param name="SubscriberId">Who holds it.</param>
/// <param name="TrialEndsAt">When the trial ends (UTC).</param>
public sealed record SubscriptionTrialStarted(Guid SubscriptionId, string SubscriberId, DateTime TrialEndsAt) : IDomainEvent;
