using AwesomeAssertions;
using MasonLab.Subscriptions.Hosting.Application.Models;
using MasonLab.Subscriptions.Hosting.Application.Services;
using MasonLab.Subscriptions.Hosting.Infrastructure.Workers;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Hosting.Tests;

/// <summary>Retry timing, provider health and the worker's daily slot.</summary>
public sealed class OptionsTests
{
    private static readonly DateTime Now = new(2027, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 5)]
    [InlineData(3, 30)]
    public void Retries_follow_the_delays_and_a_later_retry_after_wins(int attempts, int seconds)
    {
        var options = new SubscriptionHostingOptions();

        options.NextAttempt(attempts, Now, null).Should().Be(Now.AddSeconds(seconds));
        options.NextAttempt(attempts, Now, Now.AddMinutes(2)).Should().Be(Now.AddMinutes(2));
        options.NextAttempt(attempts, Now, Now.AddMilliseconds(1)).Should().Be(Now.AddSeconds(seconds));
    }

    [Fact]
    public void Retries_run_out_after_the_last_delay()
    {
        new SubscriptionHostingOptions().NextAttempt(4, Now, null).Should().BeNull();
        new SubscriptionHostingOptions().NextAttempt(0, Now, null).Should().BeNull();
    }

    [Fact]
    public void Only_an_unavailable_refusal_marks_a_provider_down_and_it_comes_back_by_itself()
    {
        var health = new ProviderHealth(TimeSpan.FromSeconds(30));

        health.Report("Polar", SubscriptionError.Validation("Bad request."), Now);
        health.IsAvailable("Polar", Now).Should().BeTrue();

        health.Report("Polar", SubscriptionError.ProviderUnavailable("Down."), Now);
        health.AvailableAt("Polar", Now).Should().Be(Now.AddSeconds(30));
        health.Unavailable(Now).Should().ContainSingle().Which.Reason.Should().Be("Down.");
        health.IsAvailable("Polar", Now.AddSeconds(30)).Should().BeTrue();

        health.Report("Polar", SubscriptionError.ProviderUnavailable("Slow down.") with { RetryAt = Now.AddMinutes(5) }, Now);
        health.IsAvailable("Polar", Now.AddMinutes(4)).Should().BeFalse();
        health.ReportAvailable("Polar");
        health.IsAvailable("Polar", Now).Should().BeTrue();
    }

    [Fact]
    public void The_worker_reconciles_at_the_next_daily_slot()
    {
        SubscriptionHostingWorker.NextReconcile(Now, TimeSpan.FromHours(4)).Should().Be(Now.Date.AddDays(1).AddHours(4));
        SubscriptionHostingWorker.NextReconcile(Now.Date.AddHours(3), TimeSpan.FromHours(4)).Should().Be(Now.Date.AddHours(4));
    }
}
