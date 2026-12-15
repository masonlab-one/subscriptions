using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Application.Providers.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Infrastructure.Payments;
using MasonLab.Subscriptions.Infrastructure.Payments.Manual;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Tests;

/// <summary>A provider's report moves the subscription; a reconciliation only restores access.</summary>
public sealed class ProviderStateSyncTests
{
    private static readonly DateTime Start = new(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime End = new(2027, 4, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly Plan _plan = new("Pro") { GraceDays = 5 };

    [Fact]
    public void The_first_active_report_activates_on_the_providers_period()
    {
        var subscription = Bound();

        Apply(subscription, Report(ProviderStatus.Active), firstReport: true).Should().Be(ProviderSyncOutcome.Changed);

        subscription.State.Should().Be(SubscriptionState.Active);
        subscription.PeriodStart.Should().Be(Start);
        subscription.PeriodEnd.Should().Be(End);
        Apply(subscription, Report(ProviderStatus.Active)).Should().Be(ProviderSyncOutcome.Unchanged);
    }

    [Fact]
    public void A_later_period_renews_and_a_past_due_report_degrades_on_an_event_only()
    {
        var subscription = Active();

        Apply(subscription, Report(ProviderStatus.Active) with { PeriodStart = End, PeriodEnd = End.AddMonths(1) })
            .Should().Be(ProviderSyncOutcome.Changed);
        subscription.PeriodEnd.Should().Be(End.AddMonths(1));

        Apply(subscription, Report(ProviderStatus.PastDue), ProviderSyncMode.Reconciliation).Should().Be(ProviderSyncOutcome.Drift);
        subscription.State.Should().Be(SubscriptionState.Active);
        Apply(subscription, Report(ProviderStatus.PastDue)).Should().Be(ProviderSyncOutcome.Changed);
        subscription.State.Should().Be(SubscriptionState.PastDue);
    }

    [Fact]
    public void An_ended_provider_subscription_leaves_the_plans_grace()
    {
        var subscription = Active();
        var now = Start.AddDays(10);

        ProviderStateSync.Apply(subscription, _plan, Report(ProviderStatus.Canceled) with { Ended = true }, ProviderSyncMode.Event, false, false, now)
            .Value.Should().Be(ProviderSyncOutcome.Changed);

        subscription.State.Should().Be(SubscriptionState.Grace);
        subscription.GraceEndsAt.Should().Be(now.AddDays(5));
    }

    [Fact]
    public void A_cancelling_subscription_ended_by_the_provider_locks_without_grace()
    {
        var subscription = Active();
        subscription.Cancel(Start.AddDays(3)).Should().BeNull();

        ProviderStateSync.Apply(subscription, _plan, Report(ProviderStatus.Canceled) with { Ended = true }, ProviderSyncMode.Event, false, false, End)
            .Value.Should().Be(ProviderSyncOutcome.Changed);

        subscription.State.Should().Be(SubscriptionState.Locked);
        subscription.GraceEndsAt.Should().BeNull();
    }

    [Fact]
    public void Cancellation_at_the_provider_is_followed_and_withdrawn()
    {
        var subscription = Active();

        Apply(subscription, Report(ProviderStatus.Active) with { CancelAtPeriodEnd = true }).Should().Be(ProviderSyncOutcome.Changed);
        subscription.CancelAtPeriodEnd.Should().BeTrue();

        Apply(subscription, Report(ProviderStatus.Active)).Should().Be(ProviderSyncOutcome.Changed);
        subscription.CancelAtPeriodEnd.Should().BeFalse();
    }

    [Fact]
    public void A_refused_payment_holds_a_paid_looking_report_as_drift()
    {
        var subscription = Active();
        subscription.MarkPastDue().Should().BeNull();

        var outcome = ProviderStateSync.Apply(subscription, _plan, Report(ProviderStatus.Active), ProviderSyncMode.Event, false, true, Start);

        outcome.Value.Should().Be(ProviderSyncOutcome.Drift);
        subscription.State.Should().Be(SubscriptionState.PastDue);
    }

    [Fact]
    public void A_trialing_report_starts_the_trial()
    {
        var subscription = Bound();

        Apply(subscription, Report(ProviderStatus.Trialing)).Should().Be(ProviderSyncOutcome.Changed);

        subscription.State.Should().Be(SubscriptionState.Trialing);
        subscription.PeriodEnd.Should().Be(End);
    }

    [Fact]
    public void The_registry_resolves_providers_by_name_and_role()
    {
        var registry = new PaymentProviderRegistry([new ManualPaymentProvider()]);

        registry.Resolve<IPaymentRefunds>(PaymentProviders.Manual).IsSuccess.Should().BeTrue();
        registry.Resolve<IPaymentCheckout>(PaymentProviders.Manual).Error!.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        registry.Resolve<IPaymentRefunds>("Polar").Error!.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        registry.ResolveCheckout(Bound()).IsSuccess.Should().BeFalse();
        FluentActions.Invoking(() => new PaymentProviderRegistry([new ManualPaymentProvider(), new ManualPaymentProvider()]))
            .Should().Throw<ArgumentException>();
    }

    private Subscription Bound()
    {
        var subscription = new Subscription("org-1", _plan.Id, Guid.NewGuid(), PaymentProviders.Polar);
        subscription.BindProvider(PaymentProviders.Polar, "cus_1", "sub_1").Should().BeNull();
        return subscription;
    }

    private Subscription Active()
    {
        var subscription = Bound();
        Apply(subscription, Report(ProviderStatus.Active), firstReport: true);
        return subscription;
    }

    private ProviderSyncOutcome Apply(
        Subscription subscription, ProviderSubscriptionState state, ProviderSyncMode mode = ProviderSyncMode.Event, bool firstReport = false) =>
        ProviderStateSync.Apply(subscription, _plan, state, mode, firstReport, false, Start).Value;

    private static ProviderSubscriptionState Report(ProviderStatus status) =>
        new("sub_1", "cus_1", "org-1", null, "prod_1", status, false, false, Start, End, Start);
}
