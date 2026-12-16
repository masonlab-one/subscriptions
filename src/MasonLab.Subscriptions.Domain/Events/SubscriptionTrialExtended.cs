using MasonLab.SharedKernel.Events;

namespace MasonLab.Subscriptions.Domain.Events;

/// <summary>A trial was extended.</summary>
/// <param name="SubscriptionId">The subscription.</param>
/// <param name="SubscriberId">Who holds it.</param>
/// <param name="TrialEndsAt">When the trial now ends (UTC).</param>
public sealed record SubscriptionTrialExtended(Guid SubscriptionId, string SubscriberId, DateTime TrialEndsAt) : IDomainEvent;
