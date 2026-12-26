using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Hosting.Application.Interfaces;

/// <summary>
/// Sends the sweep's reminders (trial ending, grace ending, renewal upcoming). The default sends nothing. Write the
/// request to your own outbox rather than sending mail inline: the sweep saves after this returns.
/// </summary>
public interface ISubscriptionNotifier
{
    /// <summary>Asks for a reminder to be sent.</summary>
    /// <param name="subscription">The subscription it is about.</param>
    /// <param name="reminder"><see cref="SubscriptionAction.TrialEnding"/>, <see cref="SubscriptionAction.GraceEnding"/> or <see cref="SubscriptionAction.RenewalUpcoming"/>.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>A task that completes when the request is recorded.</returns>
    Task NotifyAsync(Subscription subscription, SubscriptionAction reminder, CancellationToken cancellationToken = default);
}
