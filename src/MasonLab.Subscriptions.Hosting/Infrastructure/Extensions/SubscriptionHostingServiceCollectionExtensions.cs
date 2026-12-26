using MasonLab.Subscriptions.Hosting.Application.Interfaces;
using MasonLab.Subscriptions.Hosting.Application.Models;
using MasonLab.Subscriptions.Hosting.Application.Services;
using MasonLab.Subscriptions.Hosting.Infrastructure.Dispatch;
using MasonLab.Subscriptions.Hosting.Infrastructure.Notifications;
using MasonLab.Subscriptions.Hosting.Persistence.Runners;
using MasonLab.Subscriptions.Hosting.Persistence.Stores;
using MasonLab.Subscriptions.Infrastructure.Payments;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace MasonLab.Subscriptions.Hosting.Infrastructure.Extensions;

/// <summary>Registers subscription hosting.</summary>
public static class SubscriptionHostingServiceCollectionExtensions
{
    /// <summary>
    /// Registers the webhook receiver and processor, the sweep and reconcile runners, and provider health, on the EF Core
    /// tables of <typeparamref name="TContext"/>. Nothing runs in the background until you call
    /// <see cref="SubscriptionHostingBuilder.AddWorker"/> or call the services from your own jobs.
    /// </summary>
    /// <typeparam name="TContext">Your context, with the subscription model applied and registered with <c>AddDbContextFactory</c>.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Changes the options.</param>
    /// <returns>A builder to swap parts or add the worker.</returns>
    public static SubscriptionHostingBuilder AddSubscriptionHosting<TContext>(
        this IServiceCollection services, Action<SubscriptionHostingOptions>? configure = null)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        var options = services.AddOptions<SubscriptionHostingOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<PaymentProviderRegistry>();
        services.TryAddSingleton(s => new ProviderHealth(s.GetRequiredService<IOptions<SubscriptionHostingOptions>>().Value.ProviderCooldown));
        services.TryAddScoped<IWebhookInbox, EfWebhookInbox<TContext>>();
        services.TryAddScoped<IWebhookDispatcher, InboxPollingDispatcher>();
        services.TryAddScoped<IProviderEventApplier, EfProviderEventApplier<TContext>>();
        services.TryAddScoped<ISubscriptionNotifier, NoSubscriptionNotifier>();
        services.TryAddScoped<WebhookReceiver>();
        services.TryAddScoped<WebhookProcessor>();
        services.TryAddScoped<ISubscriptionSweepRunner, SubscriptionSweepRunner<TContext>>();
        services.TryAddScoped<IProviderReconcileRunner, ProviderReconcileRunner<TContext>>();
        return new SubscriptionHostingBuilder(services);
    }
}
