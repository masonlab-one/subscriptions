using MasonLab.Subscriptions.Hosting.Application.Models;
using MasonLab.Subscriptions.Hosting.Application.Services;
using MasonLab.Subscriptions.Hosting.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MasonLab.Subscriptions.Hosting.Infrastructure.Workers;

/// <summary>
/// The optional built-in worker: polls the inbox for due webhook deliveries, sweeps on an interval and reconciles once
/// a day. Every step is safe to run on several servers at once. Leave it out when your own queue and scheduler call the
/// same services.
/// </summary>
/// <param name="services">Creates a scope per step.</param>
/// <param name="options">Hosting options.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The log.</param>
public sealed partial class SubscriptionHostingWorker(
    IServiceScopeFactory services,
    IOptions<SubscriptionHostingOptions> options,
    TimeProvider time,
    ILogger<SubscriptionHostingWorker> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        var now = time.GetUtcNow().UtcDateTime;
        var nextSweep = now;
        var nextReconcile = NextReconcile(now, settings.ReconcileTimeOfDay);
        while (!stoppingToken.IsCancellationRequested)
        {
            await RunStepAsync("webhooks", static (s, ct) => s.GetRequiredService<WebhookProcessor>().ProcessDueAsync(ct), stoppingToken).ConfigureAwait(false);

            now = time.GetUtcNow().UtcDateTime;
            if (now >= nextSweep)
            {
                await RunStepAsync("sweep", static (s, ct) => s.GetRequiredService<ISubscriptionSweepRunner>().RunAsync(ct), stoppingToken).ConfigureAwait(false);
                nextSweep = now + settings.SweepInterval;
            }

            if (now >= nextReconcile)
            {
                await RunStepAsync("reconcile", static (s, ct) => s.GetRequiredService<IProviderReconcileRunner>().RunAsync(ct), stoppingToken).ConfigureAwait(false);
                nextReconcile = NextReconcile(now, settings.ReconcileTimeOfDay);
            }

            try
            {
                await Task.Delay(settings.PollInterval, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    internal static DateTime NextReconcile(DateTime now, TimeSpan timeOfDay)
    {
        var today = now.Date + timeOfDay;
        return today > now ? today : today.AddDays(1);
    }

    private async Task RunStepAsync<T>(string step, Func<IServiceProvider, CancellationToken, Task<T>> run, CancellationToken stoppingToken)
    {
        try
        {
            var scope = services.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                await run(scope.ServiceProvider, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
        catch (Exception exception)
        {
            // One failed step must not stop the worker; the next round tries again.
            LogStepFailed(exception, step);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Subscription hosting step {Step} failed.")]
    private partial void LogStepFailed(Exception exception, string step);
}
