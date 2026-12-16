using System.Net;
using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Providers.Services;
using MasonLab.Subscriptions.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace MasonLab.Subscriptions.Polar.Tests;

/// <summary>
/// The pipeline AddPolarPayments adds: reads retry once, POST and PATCH never, a 429 neither retries nor opens the
/// circuit, and the provider answers a 429 with the time Polar asked to wait.
/// </summary>
public sealed class ResilienceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("GET", 2)]
    [InlineData("POST", 1)]
    [InlineData("PATCH", 1)]
    public async Task A_failed_call_is_retried_only_when_it_is_safe(string method, int expectedCalls)
    {
        var failing = new Failing(HttpStatusCode.ServiceUnavailable);
        await using var services = Pipeline(failing);

        using var response = await Client(services).SendAsync(new HttpRequestMessage(new HttpMethod(method), "https://polar.test/v1/checkouts/"), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        failing.Calls.Should().Be(expectedCalls);
    }

    [Fact]
    public async Task Many_throttled_reads_are_answered_at_once_and_leave_the_circuit_closed()
    {
        var throttled = new Failing(HttpStatusCode.TooManyRequests, failures: 150);
        await using var services = Pipeline(throttled);
        var client = Client(services);
        for (var i = 0; i < 150; i++)
        {
            using var refused = await client.GetAsync(new Uri("https://polar.test/v1/subscriptions/sub_1"), Ct);
            refused.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        }

        throttled.Calls.Should().Be(150, "a 429 is not retried");
        using var answered = await client.GetAsync(new Uri("https://polar.test/v1/subscriptions/sub_1"), Ct);
        answered.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, false)]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    [InlineData(HttpStatusCode.RequestTimeout, true)]
    [InlineData(HttpStatusCode.NotFound, false)]
    public void Only_failures_other_than_throttling_are_transient(HttpStatusCode status, bool transient)
    {
        using var response = new HttpResponseMessage(status);

        PolarResilience.IsTransientFailure(Outcome.FromResult(response)).Should().Be(transient);
        PolarResilience.IsTransientFailure(Outcome.FromException<HttpResponseMessage>(new HttpRequestException("down"))).Should().BeTrue();
    }

    [Fact]
    public void The_attempts_fit_inside_the_total_and_the_call_timeout()
    {
        var options = new HttpStandardResilienceOptions();

        PolarResilience.Configure(options);

        options.Retry.MaxRetryAttempts.Should().Be(1);
        (options.AttemptTimeout.Timeout * 2 + options.Retry.Delay).Should().BeLessThanOrEqualTo(options.TotalRequestTimeout.Timeout);
        options.TotalRequestTimeout.Timeout.Should().BeLessThan(new PolarOptions().CallTimeout);
    }

    [Fact]
    public async Task A_throttled_call_says_when_to_call_again()
    {
        var fake = new FakePolar().Answer(HttpStatusCode.TooManyRequests, "{}", ("Retry-After", "30"));

        var error = (await Polar.Provider(fake).GetSubscriptionAsync("sub_1", Ct)).Error!;

        error.Code.Should().Be(SubscriptionErrorCodes.ProviderUnavailable);
        error.RetryAt.Should().Be(Polar.Now.UtcDateTime.AddSeconds(30));
    }

    [Fact]
    public async Task An_outage_without_a_retry_after_names_no_time()
    {
        var fake = new FakePolar().Answer(HttpStatusCode.BadGateway);

        (await Polar.Provider(fake).GetSubscriptionAsync("sub_1", Ct)).Error!.RetryAt.Should().BeNull();
    }

    [Theory]
    [InlineData(null, 60)]
    [InlineData("soon", 60)]
    [InlineData("0", 1)]
    [InlineData("120", 120)]
    [InlineData("99999", 900)]
    [InlineData("Tue, 01 Dec 2026 12:05:00 GMT", 300)]
    public void Retry_after_is_read_and_bounded(string? header, int expectedSeconds)
    {
        var now = Polar.Now.UtcDateTime;

        ProviderRetryAfter.Until(header, now).Should().Be(now.AddSeconds(expectedSeconds));
    }

    private static HttpClient Client(ServiceProvider services) =>
        services.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(PolarPaymentProvider));

    private static ServiceProvider Pipeline(Failing handler)
    {
        var services = new ServiceCollection();
        services.ConfigureHttpClientDefaults(http => http.AddStandardResilienceHandler());
        services.AddPolarPayments().ConfigurePrimaryHttpMessageHandler(() => handler);
        return services.BuildServiceProvider();
    }

    // Answers the first failures with the given status, then 200.
    private sealed class Failing(HttpStatusCode status, int failures = int.MaxValue) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(Calls <= failures ? status : HttpStatusCode.OK));
        }
    }
}
