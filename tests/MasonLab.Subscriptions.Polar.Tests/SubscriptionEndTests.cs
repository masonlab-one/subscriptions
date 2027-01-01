using System.Net;
using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Polar.Tests;

public sealed class SubscriptionEndTests
{
    private const string EndedAt = "2026-12-01T12:00:00Z";
    private const string AlreadyCanceled = """{ "error": "AlreadyCanceledSubscription", "detail": "This subscription is already canceled or will be at the end of the period." }""";
    private const string MissingScope = """{ "error": "insufficient_scope", "error_description": "The request requires higher privileges than provided by the access token." }""";

    private static readonly DateTime Ended = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Ending_revokes_the_subscription_in_one_call_and_says_when_access_ended()
    {
        var fake = new FakePolar().Answer(HttpStatusCode.OK, Polar.SubscriptionJson("canceled", EndedAt));

        var result = await Polar.Provider(fake).EndAsync("sub/1", Ct);

        result.Value!.AccessEndsAt.Should().Be(Ended);
        result.Value.AccessEndsAt.Kind.Should().Be(DateTimeKind.Utc);
        var request = fake.Requests.Should().ContainSingle().Subject;
        request.Method.Should().Be(HttpMethod.Patch);
        request.Uri.AbsoluteUri.Should().Be("https://polar.test/v1/subscriptions/sub%2F1");
        request.Json.EnumerateObject().Should().ContainSingle().Which.Name.Should().Be("revoke");
        request.Json.GetProperty("revoke").GetBoolean().Should().BeTrue();
    }

    [Theory]
    [InlineData("canceled", EndedAt)]
    [InlineData("incomplete_expired", null)]
    public async Task One_that_has_already_ended_is_a_success_with_the_date_it_ended(string status, string? endedAt)
    {
        var fake = new FakePolar();
        for (var call = 0; call < 2; call++)
        {
            fake.Answer(HttpStatusCode.Forbidden, AlreadyCanceled).Answer(HttpStatusCode.OK, Polar.SubscriptionJson(status, endedAt));
        }

        var first = await Polar.Provider(fake).EndAsync("sub_1", Ct);
        var again = await Polar.Provider(fake).EndAsync("sub_1", Ct);

        first.Value!.AccessEndsAt.Should().Be(endedAt is null ? new DateTime(2026, 12, 1, 0, 0, 5, DateTimeKind.Utc) : Ended);
        again.Should().Be(first);
        fake.Requests.Select(r => r.Method).Should().Equal(HttpMethod.Patch, HttpMethod.Get, HttpMethod.Patch, HttpMethod.Get);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, MissingScope, "canceled", true)]
    [InlineData(HttpStatusCode.Conflict, "{}", "canceled", true)]
    [InlineData(HttpStatusCode.Gone, "not json", "canceled", true)]
    [InlineData(HttpStatusCode.Forbidden, AlreadyCanceled, "active", false)]
    public async Task After_a_refusal_the_subscription_itself_decides_whether_it_has_ended(
        HttpStatusCode refusal, string body, string status, bool ended)
    {
        var fake = new FakePolar()
            .Answer(refusal, body)
            .Answer(HttpStatusCode.OK, Polar.SubscriptionJson(status, ended ? EndedAt : null));

        (await Polar.Provider(fake).EndAsync("sub_1", Ct)).IsSuccess.Should().Be(ended);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, AlreadyCanceled, SubscriptionErrorCodes.Conflict)]
    [InlineData(HttpStatusCode.Forbidden, MissingScope, SubscriptionErrorCodes.ProviderSetup)]
    [InlineData(HttpStatusCode.Forbidden, "", SubscriptionErrorCodes.ProviderSetup)]
    [InlineData(HttpStatusCode.Conflict, "{}", SubscriptionErrorCodes.Conflict)]
    public async Task One_still_running_after_a_refusal_is_an_error_that_keeps_the_status(HttpStatusCode refusal, string body, string code)
    {
        var fake = new FakePolar().Answer(refusal, body).Answer(HttpStatusCode.OK, Polar.SubscriptionJson());

        var error = (await Polar.Provider(fake).EndAsync("sub_1", Ct)).Error!;

        (error.Code, error.ProviderStatusCode).Should().Be((code, (int)refusal));
    }

    [Fact]
    public async Task A_cancellation_set_for_the_period_end_is_not_an_end_and_is_never_withdrawn()
    {
        var fake = new FakePolar()
            .Answer(HttpStatusCode.Forbidden, AlreadyCanceled)
            .Answer(HttpStatusCode.OK, Polar.SubscriptionJson(cancelAtPeriodEnd: true));

        var error = (await Polar.Provider(fake).EndAsync("sub_1", Ct)).Error!;

        (error.Code, error.ProviderStatusCode).Should().Be((SubscriptionErrorCodes.Conflict, 403));
        fake.Requests.Should().HaveCount(2);
        fake.Requests.Should().NotContain(r => r.Body != null && r.Body.Contains("cancel_at_period_end"));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, SubscriptionErrorCodes.ProviderSetup)]
    [InlineData(HttpStatusCode.NotFound, SubscriptionErrorCodes.NotFound)]
    [InlineData(HttpStatusCode.UnprocessableEntity, SubscriptionErrorCodes.Conflict)]
    [InlineData(HttpStatusCode.RequestTimeout, SubscriptionErrorCodes.ProviderUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests, SubscriptionErrorCodes.ProviderUnavailable)]
    [InlineData(HttpStatusCode.ServiceUnavailable, SubscriptionErrorCodes.ProviderUnavailable)]
    public async Task A_refusal_that_explains_itself_is_answered_without_a_second_call(HttpStatusCode status, string code)
    {
        var fake = new FakePolar().Answer(status);

        var error = (await Polar.Provider(fake).EndAsync("sub_1", Ct)).Error!;

        (error.Code, error.ProviderStatusCode).Should().Be((code, (int)status));
        fake.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task A_refusal_that_cannot_be_checked_is_unavailable_and_safe_to_call_again()
    {
        var down = new FakePolar().Answer(HttpStatusCode.Forbidden, AlreadyCanceled).Answer(HttpStatusCode.BadGateway);
        var unreadable = new FakePolar().Answer(HttpStatusCode.Forbidden, AlreadyCanceled).Answer(HttpStatusCode.OK, "{}");
        var unreachable = new FakePolar().Throw(new HttpRequestException("refused"));

        foreach (var fake in new[] { down, unreadable, unreachable })
        {
            (await Polar.Provider(fake).EndAsync("sub_1", Ct)).Error!.Code.Should().Be(SubscriptionErrorCodes.ProviderUnavailable);
        }
    }

    [Fact]
    public async Task An_accepted_call_whose_subscription_still_runs_is_not_a_success()
    {
        var fake = new FakePolar().Answer(HttpStatusCode.OK, Polar.SubscriptionJson(cancelAtPeriodEnd: true));

        (await Polar.Provider(fake).EndAsync("sub_1", Ct)).Error!.Code.Should().Be(SubscriptionErrorCodes.ProviderUnavailable);
    }

    [Fact]
    public async Task Every_Polar_subscription_can_be_ended_and_asking_calls_nobody()
    {
        var fake = new FakePolar();
        var provider = Polar.Provider(fake);

        provider.Should().BeAssignableTo<IPaymentSubscriptionEnding>();
        (await provider.CanEndAsync("sub_1", Ct)).Value.Should().BeTrue();
        fake.Requests.Should().BeEmpty();
    }
}
