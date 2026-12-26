using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Hosting.Application.Interfaces;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Hosting.Infrastructure.Notifications;

/// <summary>The default notifier: sends no reminders.</summary>
public sealed class NoSubscriptionNotifier : ISubscriptionNotifier
{
    /// <inheritdoc />
    public Task NotifyAsync(Subscription subscription, SubscriptionAction reminder, CancellationToken cancellationToken = default) => Task.CompletedTask;
}
