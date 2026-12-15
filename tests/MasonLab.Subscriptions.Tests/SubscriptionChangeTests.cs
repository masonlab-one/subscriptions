using AwesomeAssertions;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Tests;

/// <summary>
/// The scheduled change, the credit balance and the restarted cycle of a paid upgrade: each refuses bad input with a
/// Validation error or an absent edge with a Conflict, and changes nothing when it does.
/// </summary>
public class SubscriptionChangeTests
{
    private static readonly DateTime Now = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid CurrentPrice = Guid.NewGuid();
    private static readonly Guid OtherPrice = Guid.NewGuid();

    [Theory]
    [InlineData(SubscriptionState.Active)]
    [InlineData(SubscriptionState.PastDue)]
    [InlineData(SubscriptionState.Grace)]
    [InlineData(SubscriptionState.Locked)]
    public void ScheduleChange_keeps_the_price_for_the_next_renewal_without_touching_the_entitlements(SubscriptionState state)
    {
        var subscription = In(state);
        var version = subscription.EntitlementVersion;

        subscription.ScheduleChange(OtherPrice).Should().BeNull();

        subscription.PendingPriceId.Should().Be(OtherPrice);
        subscription.PriceId.Should().Be(CurrentPrice);
        subscription.EntitlementVersion.Should().Be(version);
    }

    [Fact]
    public void Scheduling_again_replaces_the_change_and_clearing_it_withdraws_it()
    {
        var subscription = In(SubscriptionState.Active);
        var third = Guid.NewGuid();

        subscription.ScheduleChange(OtherPrice).Should().BeNull();
        subscription.ScheduleChange(third).Should().BeNull();
        subscription.PendingPriceId.Should().Be(third);

        subscription.ClearPendingChange().Should().BeNull();
        subscription.PendingPriceId.Should().BeNull();
        subscription.ClearPendingChange()!.Code.Should().Be(SubscriptionErrorCodes.Conflict, "nothing is scheduled any more");
    }

    [Fact]
    public void ScheduleChange_refuses_the_current_price_an_empty_one_a_trial_and_a_cancelling_subscription()
    {
        In(SubscriptionState.Active).ScheduleChange(CurrentPrice)!.Code.Should().Be(SubscriptionErrorCodes.Validation);
        In(SubscriptionState.Active).ScheduleChange(Guid.Empty)!.Code.Should().Be(SubscriptionErrorCodes.Validation);
        In(SubscriptionState.Trialing).ScheduleChange(OtherPrice)!.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        In(SubscriptionState.Incomplete).ScheduleChange(OtherPrice)!.Code.Should().Be(SubscriptionErrorCodes.Conflict);

        var cancelling = In(SubscriptionState.Active);
        cancelling.Cancel(Now).Should().BeNull();
        cancelling.ScheduleChange(OtherPrice)!.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        cancelling.PendingPriceId.Should().BeNull();
    }

    [Fact]
    public void Cancelling_and_moving_to_another_price_each_clear_the_scheduled_change()
    {
        var cancelled = In(SubscriptionState.Active);
        cancelled.ScheduleChange(OtherPrice).Should().BeNull();
        cancelled.Cancel(Now).Should().BeNull();
        cancelled.PendingPriceId.Should().BeNull();

        var moved = In(SubscriptionState.Active);
        moved.ScheduleChange(OtherPrice).Should().BeNull();
        var plan = Guid.NewGuid();
        moved.ChangePlan(plan, Price.Create(plan, "USD", BillingInterval.Monthly, 20m).Value!);
        moved.PendingPriceId.Should().BeNull();
    }

    [Fact]
    public void RestartCycle_starts_a_new_cycle_on_the_upgrade_day_and_withdraws_a_cancellation()
    {
        var subscription = In(SubscriptionState.Active);
        subscription.Cancel(Now).Should().BeNull();
        var cycle = subscription.CycleId;
        var upgradeDay = Now.AddDays(10);

        subscription.RestartCycle(upgradeDay, upgradeDay.AddYears(1)).Should().BeNull();

        subscription.CycleId.Should().Be(cycle + 1);
        subscription.PeriodStart.Should().Be(upgradeDay);
        subscription.PeriodEnd.Should().Be(upgradeDay.AddYears(1));
        subscription.RenewalAt.Should().Be(upgradeDay.AddYears(1));
        subscription.CancelAtPeriodEnd.Should().BeFalse();
    }

    [Theory]
    [InlineData(SubscriptionState.Trialing)]
    [InlineData(SubscriptionState.PastDue)]
    [InlineData(SubscriptionState.Locked)]
    public void RestartCycle_is_an_edge_of_active_alone(SubscriptionState state)
    {
        var subscription = In(state);
        var cycle = subscription.CycleId;

        subscription.RestartCycle(Now, Now.AddMonths(1))!.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        subscription.CycleId.Should().Be(cycle);
    }

    private static Subscription In(SubscriptionState state)
    {
        var subscription = new Subscription("subscriber-1", Guid.NewGuid(), CurrentPrice, PaymentProviders.Manual);
        SubscriptionError?[] steps = state switch
        {
            SubscriptionState.Trialing => [subscription.StartTrial(Now, Now.AddDays(14))],
            SubscriptionState.Active => [subscription.Activate(Now, Now.AddMonths(1))],
            SubscriptionState.PastDue => [subscription.Activate(Now, Now.AddMonths(1)), subscription.MarkPastDue()],
            SubscriptionState.Grace => [subscription.StartTrial(Now, Now.AddDays(14)), subscription.EnterGrace(Now.AddDays(21))],
            SubscriptionState.Locked =>
            [
                subscription.StartTrial(Now, Now.AddDays(14)),
                subscription.EnterGrace(Now.AddDays(21)),
                subscription.Lock(LockReason.GraceEnded),
            ],
            _ => [],
        };

        steps.Should().AllSatisfy(step => step.Should().BeNull());
        return subscription;
    }
}
