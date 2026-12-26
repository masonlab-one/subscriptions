using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace MasonLab.Subscriptions.Stripe;

/// <summary>
/// Stripe's resilience pipeline, added by <see cref="StripeServiceCollectionExtensions.AddStripePayments"/> in place of
/// any default one. Every POST carries an <c>Idempotency-Key</c>, so a retried checkout, change or refund runs once at
/// Stripe: any call is retried twice on a 5xx, a 408 or a dropped connection. A 429 is neither retried nor counted by
/// the circuit breaker; the caller waits until <see cref="MasonLab.Subscriptions.SharedKernel.Results.SubscriptionError.RetryAt"/>.
/// </summary>
public static class StripeResilience
{
    /// <summary>Stripe's bounds: two retries from half a second, 5 seconds an attempt, 14 seconds in all.</summary>
    /// <param name="options">The standard pipeline's options.</param>
    public static void Configure(HttpStandardResilienceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Retry.ShouldHandle = args => ValueTask.FromResult(IsTransientFailure(args.Outcome));
        options.CircuitBreaker.ShouldHandle = args => ValueTask.FromResult(IsTransientFailure(args.Outcome));
        options.Retry.MaxRetryAttempts = 2;
        options.Retry.Delay = TimeSpan.FromMilliseconds(500);
        options.Retry.BackoffType = DelayBackoffType.Exponential;
        options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(5);
        options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(14);
    }

    /// <summary>The standard pipeline's transient outcomes (5xx, 408, a failed or timed-out attempt) other than a 429.</summary>
    /// <param name="outcome">An attempt's outcome.</param>
    /// <returns>True when a retry may help.</returns>
    public static bool IsTransientFailure(Outcome<HttpResponseMessage> outcome) =>
        outcome.Result?.StatusCode != HttpStatusCode.TooManyRequests && HttpClientResiliencePredicates.IsTransient(outcome);

    /// <summary>Replaces any resilience handler on <paramref name="builder"/> (such as one every client gets by default) with Stripe's.</summary>
    /// <param name="builder">Stripe's HTTP client builder.</param>
    /// <returns>The builder.</returns>
    public static IHttpClientBuilder UseStripeResilience(this IHttpClientBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
#pragma warning disable EXTEXP0001 // Experimental, and the only way to replace a pipeline ConfigureHttpClientDefaults added.
        builder.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
        builder.AddStandardResilienceHandler(Configure);
        return builder;
    }
}
