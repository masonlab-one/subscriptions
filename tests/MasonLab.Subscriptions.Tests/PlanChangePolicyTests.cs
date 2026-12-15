using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Plans.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Tests;

/// <summary>
/// Upgrades now or at renewal, downgrades only at renewal, by monthly amount (a yearly price counts a twelfth),
/// interval-only changes, withdrawing a scheduled change, trials at once, and which periods earn credit.
/// </summary>
public sealed class PlanChangePolicyTests
{
    private static readonly Guid Pro = Guid.NewGuid();
    private static readonly Guid Max = Guid.NewGuid();

    private static readonly Price ProMonthly = PriceOf(Pro, BillingInterval.Monthly, 10m);
    private static readonly Price ProYearly = PriceOf(Pro, BillingInterval.Yearly, 100m);
    private static readonly Price MaxMonthly = PriceOf(Max, BillingInterval.Monthly, 30m);
    private static readonly Price MaxYearly = PriceOf(Max, BillingInterval.Yearly, 120m);

    [Fact]
    public void A_dearer_plan_now_is_an_upgrade_awaiting_payment()
    {
        Decide(SubscriptionState.Active, ProMonthly, MaxMonthly, immediate: true).Value.Should().Be(PlanChangeOutcome.AwaitingPayment);
        PlanChangePolicy.DirectionOf(ProMonthly, MaxMonthly).Should().Be(PlanChangeDirection.Upgrade);
    }

    [Fact]
    public void A_dearer_plan_at_the_renewal_is_scheduled()
    {
        Decide(SubscriptionState.Active, ProMonthly, MaxMonthly, immediate: false).Value.Should().Be(PlanChangeOutcome.Scheduled);
    }

    [Fact]
    public void A_cheaper_plan_is_scheduled_and_refused_now()
    {
        Decide(SubscriptionState.Active, MaxMonthly, ProMonthly, immediate: false).Value.Should().Be(PlanChangeOutcome.Scheduled);
        ShouldRefuse(Decide(SubscriptionState.Active, MaxMonthly, ProMonthly, immediate: true), PlanChangePolicy.DowngradeAtRenewalOnly);
        PlanChangePolicy.DirectionOf(MaxMonthly, ProMonthly).Should().Be(PlanChangeDirection.Downgrade);
    }

    [Fact]
    public void Monthly_to_yearly_on_the_same_plan_is_an_upgrade_and_back_a_downgrade_whatever_the_discount()
    {
        PlanChangePolicy.DirectionOf(ProMonthly, ProYearly).Should().Be(PlanChangeDirection.Upgrade, "100 a year is cheaper per month than 10");
        PlanChangePolicy.DirectionOf(ProYearly, ProMonthly).Should().Be(PlanChangeDirection.Downgrade);
        Decide(SubscriptionState.Active, ProMonthly, ProYearly, immediate: true).Value.Should().Be(PlanChangeOutcome.AwaitingPayment);
        ShouldRefuse(Decide(SubscriptionState.Active, ProYearly, ProMonthly, immediate: true), PlanChangePolicy.DowngradeAtRenewalOnly);
        Decide(SubscriptionState.Active, ProYearly, ProMonthly, immediate: false).Value.Should().Be(PlanChangeOutcome.Scheduled);
    }

    [Fact]
    public void Across_plans_the_monthly_amount_decides_and_a_tie_counts_only_a_move_to_yearly_up()
    {
        PlanChangePolicy.MonthlyAmount(MaxYearly).Should().Be(10m);
        PlanChangePolicy.DirectionOf(ProYearly, MaxMonthly).Should().Be(PlanChangeDirection.Upgrade, "30 a month beats 100 a year");
        PlanChangePolicy.DirectionOf(MaxMonthly, ProYearly).Should().Be(PlanChangeDirection.Downgrade);
        PlanChangePolicy.DirectionOf(ProMonthly, MaxYearly).Should().Be(PlanChangeDirection.Upgrade, "an equal 10 a month, billed yearly");
        PlanChangePolicy.DirectionOf(MaxYearly, ProMonthly).Should().Be(PlanChangeDirection.Downgrade);
    }

    [Fact]
    public void The_current_price_clears_a_scheduled_change_or_is_unchanged()
    {
        var subscription = Subscription(SubscriptionState.Active);
        ShouldRefuse(PlanChangePolicy.Decide(subscription, ProMonthly, ProMonthly, immediate: false), PlanChangePolicy.PlanUnchanged);

        subscription.ScheduleChange(MaxMonthly.Id).Should().BeNull();
        PlanChangePolicy.Decide(subscription, ProMonthly, PriceOf(Pro, BillingInterval.Monthly, 2000m, "PKR"), immediate: false)
            .Value.Should().Be(PlanChangeOutcome.Cleared, "the same plan and interval in another currency is still the current price");
    }

    [Theory]
    [InlineData(SubscriptionState.Trialing)]
    [InlineData(SubscriptionState.Incomplete)]
    public void A_trial_changes_at_once_up_or_down(SubscriptionState state)
    {
        Decide(state, MaxMonthly, ProMonthly, immediate: true).Value.Should().Be(PlanChangeOutcome.Applied);
        Decide(state, ProMonthly, MaxMonthly, immediate: false).Value.Should().Be(PlanChangeOutcome.Applied);
    }

    [Fact]
    public void A_cancelling_subscription_changes_nothing_until_the_cancellation_is_withdrawn()
    {
        var subscription = Subscription(SubscriptionState.Active);
        subscription.Cancel(new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc)).Should().BeNull();

        ShouldRefuse(PlanChangePolicy.Decide(subscription, ProMonthly, MaxMonthly, immediate: true), PlanChangePolicy.ChangeWhileCancelling);
        ShouldRefuse(PlanChangePolicy.Decide(subscription, ProMonthly, MaxMonthly, immediate: false), PlanChangePolicy.ChangeWhileCancelling);
    }

    [Fact]
    public void Only_a_paid_active_self_serve_period_in_the_same_currency_earns_credit()
    {
        var active = Subscription(SubscriptionState.Active);
        PlanChangePolicy.EarnsCredit(active, BillingMode.Subscription, ProMonthly, MaxMonthly, currentPeriodUnpaid: false).Should().BeTrue();
        PlanChangePolicy.EarnsCredit(active, BillingMode.Subscription, ProMonthly, MaxMonthly, currentPeriodUnpaid: true).Should().BeFalse("an unpaid period");
        PlanChangePolicy.EarnsCredit(active, BillingMode.Contract, ProMonthly, MaxMonthly, currentPeriodUnpaid: false).Should().BeFalse("a contract");
        PlanChangePolicy.EarnsCredit(Subscription(SubscriptionState.Trialing), BillingMode.Subscription, ProMonthly, MaxMonthly, currentPeriodUnpaid: false)
            .Should().BeFalse("a trial");
        PlanChangePolicy.EarnsCredit(Subscription(SubscriptionState.PastDue), BillingMode.Subscription, ProMonthly, MaxMonthly, currentPeriodUnpaid: false)
            .Should().BeFalse("a past-due period");
        PlanChangePolicy.EarnsCredit(active, BillingMode.Subscription, ProMonthly, PriceOf(Max, BillingInterval.Monthly, 9000m, "PKR"), currentPeriodUnpaid: false)
            .Should().BeFalse("nothing converts between currencies");
        PlanChangePolicy.EarnsCredit(active, BillingMode.Subscription, PriceOf(Pro, BillingInterval.Monthly, 0m), MaxMonthly, currentPeriodUnpaid: false)
            .Should().BeFalse("a free period");
    }

    private static Price PriceOf(Guid planId, BillingInterval interval, decimal amount, string currency = "USD") =>
        Price.Create(planId, currency, interval, amount).Value!;

    private static Subscription Subscription(SubscriptionState state)
    {
        var now = new DateTime(2027, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        var subscription = new Subscription("subscriber-1", Pro, ProMonthly.Id);
        SubscriptionError?[] steps = state switch
        {
            SubscriptionState.Trialing => [subscription.StartTrial(now, now.AddDays(14))],
            SubscriptionState.Active => [subscription.Activate(now, now.AddMonths(1))],
            SubscriptionState.PastDue => [subscription.Activate(now, now.AddMonths(1)), subscription.MarkPastDue()],
            SubscriptionState.Grace => [subscription.StartTrial(now, now.AddDays(14)), subscription.EnterGrace(now.AddDays(21))],
            SubscriptionState.Locked =>
            [
                subscription.StartTrial(now, now.AddDays(14)),
                subscription.EnterGrace(now.AddDays(21)),
                subscription.Lock(LockReason.GraceEnded),
            ],
            _ => [],
        };

        steps.Should().AllSatisfy(step => step.Should().BeNull());
        return subscription;
    }

    private static Result<PlanChangeOutcome> Decide(SubscriptionState state, Price current, Price target, bool immediate) =>
        PlanChangePolicy.Decide(Subscription(state), current, target, immediate);

    private static void ShouldRefuse(Result<PlanChangeOutcome> decision, string message)
    {
        decision.IsSuccess.Should().BeFalse();
        decision.Error!.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        decision.Error.Message.Should().Be(message);
    }
}
