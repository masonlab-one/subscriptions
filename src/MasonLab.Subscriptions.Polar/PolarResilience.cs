using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace MasonLab.Subscriptions.Polar;

/// <summary>
/// Polar's resilience pipeline, added by <see cref="PolarServiceCollectionExtensions.AddPolarPayments"/> in place of
/// any default one: a read is retried once, a POST or PATCH never (Polar takes no idempotency key, so a retried checkout
/// or refund could happen twice), and a 429 is neither retried nor counted by the circuit breaker; the caller waits
/// until <see cref="MasonLab.Subscriptions.SharedKernel.Results.SubscriptionError.RetryAt"/>.
/// </summary>
public static class PolarResilience
{
    /// <summary>Polar's bounds: one retry after half a second, 4 seconds an attempt, 9 seconds in all (inside <see cref="PolarOptions.CallTimeout"/>).</summary>
    /// <param name="options">The standard pipeline's options.</param>
    public static void Configure(HttpStandardResilienceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Retry.ShouldHandle = args => ValueTask.FromResult(IsTransientFailure(args.Outcome));
        options.CircuitBreaker.ShouldHandle = args => ValueTask.FromResult(IsTransientFailure(args.Outcome));
        options.Retry.DisableForUnsafeHttpMethods();
        options.Retry.MaxRetryAttempts = 1;
        options.Retry.Delay = TimeSpan.FromMilliseconds(500);
        options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(4);
        options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(9);
    }

    /// <summary>The standard pipeline's transient outcomes (5xx, 408, a failed or timed-out attempt) other than a 429.</summary>
    /// <param name="outcome">An attempt's outcome.</param>
    /// <returns>True when a retry may help.</returns>
    public static bool IsTransientFailure(Outcome<HttpResponseMessage> outcome) =>
        outcome.Result?.StatusCode != HttpStatusCode.TooManyRequests && HttpClientResiliencePredicates.IsTransient(outcome);

    /// <summary>Replaces any resilience handler on <paramref name="builder"/> (such as one every client gets by default) with Polar's.</summary>
    /// <param name="builder">Polar's HTTP client builder.</param>
    /// <returns>The builder.</returns>
    public static IHttpClientBuilder UsePolarResilience(this IHttpClientBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
#pragma warning disable EXTEXP0001 // Experimental, and the only way to replace a pipeline ConfigureHttpClientDefaults added.
        builder.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
        builder.AddStandardResilienceHandler(Configure);
        return builder;
    }
}
