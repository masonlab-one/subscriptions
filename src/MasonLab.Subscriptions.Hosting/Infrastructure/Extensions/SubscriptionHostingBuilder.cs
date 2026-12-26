using MasonLab.Subscriptions.Hosting.Application.Interfaces;
using MasonLab.Subscriptions.Hosting.Infrastructure.Workers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MasonLab.Subscriptions.Hosting.Infrastructure.Extensions;

/// <summary>Swaps hosting's defaults for your own parts, and turns the built-in worker on.</summary>
/// <param name="services">The service collection.</param>
public sealed class SubscriptionHostingBuilder(IServiceCollection services)
{
    /// <summary>The service collection.</summary>
    public IServiceCollection Services { get; } = services;

    /// <summary>Runs the built-in background worker in this process.</summary>
    /// <returns>This builder.</returns>
    public SubscriptionHostingBuilder AddWorker()
    {
        Services.AddHostedService<SubscriptionHostingWorker>();
        return this;
    }

    /// <summary>Hands deliveries to your queue instead of waiting for the built-in worker to poll.</summary>
    /// <typeparam name="TDispatcher">Your dispatcher.</typeparam>
    /// <returns>This builder.</returns>
    public SubscriptionHostingBuilder UseDispatcher<TDispatcher>()
        where TDispatcher : class, IWebhookDispatcher
    {
        Services.Replace(ServiceDescriptor.Scoped<IWebhookDispatcher, TDispatcher>());
        return this;
    }

    /// <summary>Keeps deliveries in your own table.</summary>
    /// <typeparam name="TInbox">Your inbox.</typeparam>
    /// <returns>This builder.</returns>
    public SubscriptionHostingBuilder UseInbox<TInbox>()
        where TInbox : class, IWebhookInbox
    {
        Services.Replace(ServiceDescriptor.Scoped<IWebhookInbox, TInbox>());
        return this;
    }

    /// <summary>Applies subscription reports, orders and disputes to your own records.</summary>
    /// <typeparam name="TApplier">Your applier.</typeparam>
    /// <returns>This builder.</returns>
    public SubscriptionHostingBuilder UseApplier<TApplier>()
        where TApplier : class, IProviderEventApplier
    {
        Services.Replace(ServiceDescriptor.Scoped<IProviderEventApplier, TApplier>());
        return this;
    }

    /// <summary>Sends the sweep's reminders.</summary>
    /// <typeparam name="TNotifier">Your notifier.</typeparam>
    /// <returns>This builder.</returns>
    public SubscriptionHostingBuilder UseNotifier<TNotifier>()
        where TNotifier : class, ISubscriptionNotifier
    {
        Services.Replace(ServiceDescriptor.Scoped<ISubscriptionNotifier, TNotifier>());
        return this;
    }

    /// <summary>Adds a consumer for a kind of provider event, such as one-off orders or refunds.</summary>
    /// <typeparam name="TConsumer">Your consumer.</typeparam>
    /// <returns>This builder.</returns>
    public SubscriptionHostingBuilder AddEventConsumer<TConsumer>()
        where TConsumer : class, IProviderEventConsumer
    {
        Services.AddScoped<IProviderEventConsumer, TConsumer>();
        return this;
    }

    /// <summary>Adds a step to the daily reconciliation run.</summary>
    /// <typeparam name="TStep">Your step.</typeparam>
    /// <returns>This builder.</returns>
    public SubscriptionHostingBuilder AddReconcileStep<TStep>()
        where TStep : class, IReconcileStep
    {
        Services.AddScoped<IReconcileStep, TStep>();
        return this;
    }
}
