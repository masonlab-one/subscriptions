using AwesomeAssertions;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Tests;

/// <summary>
/// Each state-machine edge moves the state, derives access and bumps the entitlement version; a missing edge is a
/// Conflict that leaves it untouched. Domain events are covered in DomainEventTests.
/// </summary>
public class SubscriptionStateTests
{
    private static readonly DateTime Now = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime MonthEnd = Now.AddMonths(1);
    private static readonly Guid PlanId = Guid.NewGuid();

    [Fact]
    public void A_new_subscription_is_incomplete_and_locked_with_no_events()
    {
        var subscription = NewSubscription();

        subscription.State.Should().Be(SubscriptionState.Incomplete);
        subscription.ProviderStatus.Should().Be(ProviderStatus.Incomplete);
        subscription.AccessState.Should().Be(AccessState.Locked);
        subscription.EntitlementVersion.Should().Be(0);
        subscription.CycleId.Should().Be(0);
    }

    [Fact]
    public void StartTrial_moves_an_incomplete_subscription_to_trialing_until_the_trial_ends()
    {
        var subscription = NewSubscription();
        var trialEnds = Now.AddDays(14);

        subscription.StartTrial(Now, trialEnds).Should().BeNull();

        AssertState(subscription, SubscriptionState.Trialing, AccessState.Full, ProviderStatus.Trialing);
        subscription.PeriodStart.Should().Be(Now);
        subscription.PeriodEnd.Should().Be(trialEnds);
        subscription.RenewalAt.Should().Be(trialEnds);
        subscription.EntitlementVersion.Should().Be(1);
    }

    [Theory]
    [InlineData(SubscriptionState.Incomplete)]
    [InlineData(SubscriptionState.Trialing)]
    [InlineData(SubscriptionState.Grace)]
    public void Activate_moves_to_active_and_starts_a_new_cycle(SubscriptionState from)
    {
        var subscription = In(from);
        var cycle = subscription.CycleId;

        subscription.Activate(Now, MonthEnd).Should().BeNull();

        AssertState(subscription, SubscriptionState.Active, AccessState.Full, ProviderStatus.Active);
        subscription.CycleId.Should().Be(cycle + 1);
        subscription.PeriodStart.Should().Be(Now);
        subscription.PeriodEnd.Should().Be(MonthEnd);
        subscription.GraceEndsAt.Should().BeNull();
    }

    [Fact]
    public void MarkPastDue_and_Recover_round_trip_an_active_subscription_through_past_due()
    {
        var subscription = In(SubscriptionState.Active);

        subscription.MarkPastDue().Should().BeNull();
        AssertState(subscription, SubscriptionState.PastDue, AccessState.Full, ProviderStatus.PastDue);
        subscription.Recover().Should().BeNull();

        AssertState(subscription, SubscriptionState.Active, AccessState.Full, ProviderStatus.Active);
    }

    [Theory]
    [InlineData(SubscriptionState.Trialing)]
    [InlineData(SubscriptionState.PastDue)]
    public void EnterGrace_moves_to_grace_until_it_ends(SubscriptionState from)
    {
        var subscription = In(from);
        var graceEnds = Now.AddDays(7);

        subscription.EnterGrace(graceEnds).Should().BeNull();

        AssertState(subscription, SubscriptionState.Grace, AccessState.Grace, ProviderStatus.Unpaid);
        subscription.GraceEndsAt.Should().Be(graceEnds);
    }

    [Fact]
    public void Lock_when_the_grace_ends_moves_a_grace_subscription_to_locked()
    {
        var subscription = In(SubscriptionState.Grace);

        subscription.Lock(LockReason.GraceEnded).Should().BeNull();

        AssertState(subscription, SubscriptionState.Locked, AccessState.Locked, ProviderStatus.Unpaid);
        subscription.GraceEndsAt.Should().BeNull();
    }

    [Fact]
    public void Lock_at_the_period_end_locks_a_cancelling_active_subscription()
    {
        var subscription = In(SubscriptionState.Active);
        subscription.Cancel(Now).Should().BeNull();

        subscription.Lock(LockReason.CanceledAtPeriodEnd).Should().BeNull();

        AssertState(subscription, SubscriptionState.Locked, AccessState.Locked, ProviderStatus.Canceled);
    }

    [Theory]
    [InlineData(SubscriptionState.Active)]
    [InlineData(SubscriptionState.PastDue)]
    [InlineData(SubscriptionState.Grace)]
    public void Lock_at_the_contract_term_end_locks_a_contract_subscription(SubscriptionState from)
    {
        var subscription = In(from);
        subscription.SetContractTerm(Now);

        subscription.Lock(LockReason.ContractTermEnded).Should().BeNull();

        AssertState(subscription, SubscriptionState.Locked, AccessState.Locked, ProviderStatus.Canceled);
    }

    [Theory]
    [InlineData(SubscriptionState.Active)]
    [InlineData(SubscriptionState.PastDue)]
    [InlineData(SubscriptionState.Grace)]
    public void Lock_on_a_lost_dispute_locks_and_keeps_the_providers_status(SubscriptionState from)
    {
        var subscription = In(from);
        var providerStatus = subscription.ProviderStatus;

        subscription.Lock(LockReason.DisputeLost).Should().BeNull();

        AssertState(subscription, SubscriptionState.Locked, AccessState.Locked, providerStatus);
        In(SubscriptionState.Trialing).Lock(LockReason.DisputeLost).Should().NotBeNull();
    }

    [Fact]
    public void Lock_for_an_undefined_reason_is_refused_like_an_absent_edge()
    {
        var subscription = In(SubscriptionState.Grace);
        var version = subscription.EntitlementVersion;

        var error = subscription.Lock((LockReason)999);

        error.Should().NotBeNull();
        error.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        subscription.State.Should().Be(SubscriptionState.Grace);
        subscription.EntitlementVersion.Should().Be(version);
    }

    [Fact]
    public void Activate_from_grace_starts_a_new_term_without_the_cancellation_it_lapsed_with()
    {
        var subscription = In(SubscriptionState.Active);
        subscription.Cancel(Now).Should().BeNull();
        subscription.MarkPastDue().Should().BeNull();
        subscription.EnterGrace(Now.AddDays(3)).Should().BeNull();

        subscription.Activate(MonthEnd, MonthEnd.AddMonths(1)).Should().BeNull();

        AssertState(subscription, SubscriptionState.Active, AccessState.Full, ProviderStatus.Active);
        subscription.CancelAtPeriodEnd.Should().BeFalse();
    }

    [Fact]
    public void Unlock_moves_a_locked_subscription_to_active_on_a_new_cycle_without_its_cancellation()
    {
        var subscription = In(SubscriptionState.Active);
        subscription.Cancel(Now).Should().BeNull();
        subscription.Lock(LockReason.CanceledAtPeriodEnd).Should().BeNull();
        var cycle = subscription.CycleId;

        subscription.Unlock(MonthEnd, MonthEnd.AddMonths(1)).Should().BeNull();

        AssertState(subscription, SubscriptionState.Active, AccessState.Full, ProviderStatus.Active);
        subscription.CancelAtPeriodEnd.Should().BeFalse();
        subscription.PeriodStart.Should().Be(MonthEnd);
        subscription.CycleId.Should().Be(cycle + 1);
    }

    [Fact]
    public void Cancel_and_UndoCancel_toggle_the_flag_keeping_full_access()
    {
        var subscription = In(SubscriptionState.Active);
        var version = subscription.EntitlementVersion;

        subscription.Cancel(Now).Should().BeNull();
        subscription.CancelAtPeriodEnd.Should().BeTrue();
        AssertState(subscription, SubscriptionState.Active, AccessState.Full, ProviderStatus.Active);
        subscription.UndoCancel().Should().BeNull();

        subscription.CancelAtPeriodEnd.Should().BeFalse();
        subscription.EntitlementVersion.Should().Be(version + 2);
    }

    [Fact]
    public void Cancel_ends_an_incomplete_subscription_at_once_since_it_has_no_paid_period_to_run_out()
    {
        var subscription = NewSubscription();
        var version = subscription.EntitlementVersion;

        subscription.Cancel(Now, CancellationReason.TooExpensive, " Not now ").Should().BeNull();

        AssertState(subscription, SubscriptionState.Locked, AccessState.Locked, ProviderStatus.Canceled);
        subscription.CancelAtPeriodEnd.Should().BeFalse();
        subscription.CancellationReason.Should().Be(CancellationReason.TooExpensive);
        subscription.CancellationNote.Should().Be("Not now");
        subscription.CancelRequestedAt.Should().Be(Now);
        subscription.EntitlementVersion.Should().Be(version + 1);
        subscription.Cancel(Now).Should().NotBeNull();
    }

    [Fact]
    public void Renew_advances_the_period_and_the_cycle()
    {
        var subscription = In(SubscriptionState.Active);
        var cycle = subscription.CycleId;
        var version = subscription.EntitlementVersion;
        var nextEnd = MonthEnd.AddMonths(1);

        subscription.Renew(nextEnd).Should().BeNull();

        subscription.State.Should().Be(SubscriptionState.Active);
        subscription.PeriodStart.Should().Be(MonthEnd);
        subscription.PeriodEnd.Should().Be(nextEnd);
        subscription.RenewalAt.Should().Be(nextEnd);
        subscription.CycleId.Should().Be(cycle + 1);
        subscription.EntitlementVersion.Should().Be(version + 1);
    }

    [Fact]
    public void Renew_refuses_a_period_end_that_is_not_after_the_current_one()
    {
        var subscription = In(SubscriptionState.Active);

        var error = subscription.Renew(MonthEnd);

        error.Should().NotBeNull();
        error.Code.Should().Be(SubscriptionErrorCodes.Validation);
        subscription.CycleId.Should().Be(1);
        subscription.PeriodEnd.Should().Be(MonthEnd);
    }

    [Fact]
    public void ChangePlan_moves_to_the_new_plan_and_bumps_the_entitlement_version()
    {
        var subscription = In(SubscriptionState.Active);
        var version = subscription.EntitlementVersion;
        var plan = Guid.NewGuid();
        var price = Price.Create(plan, "USD", BillingInterval.Monthly, 20m).Value!;

        subscription.ChangePlan(plan, price);

        subscription.PlanId.Should().Be(plan);
        subscription.PriceId.Should().Be(price.Id);
        subscription.EntitlementVersion.Should().Be(version + 1);
    }

    [Theory]
    [InlineData(SubscriptionState.Incomplete, AccessState.Locked)]
    [InlineData(SubscriptionState.Trialing, AccessState.Full)]
    [InlineData(SubscriptionState.Active, AccessState.Full)]
    [InlineData(SubscriptionState.PastDue, AccessState.Full)]
    [InlineData(SubscriptionState.Grace, AccessState.Grace)]
    [InlineData(SubscriptionState.Locked, AccessState.Locked)]
    public void The_access_state_follows_the_state(SubscriptionState state, AccessState access)
    {
        In(state).AccessState.Should().Be(access);
    }

    [Fact]
    public void Every_transition_bumps_the_entitlement_version()
    {
        var subscription = NewSubscription();

        SubscriptionError?[] results =
        [
            subscription.StartTrial(Now, Now.AddDays(14)),
            subscription.Activate(Now, MonthEnd),
            subscription.Renew(MonthEnd.AddMonths(1)),
            subscription.MarkPastDue(),
            subscription.EnterGrace(Now.AddDays(7)),
            subscription.Lock(LockReason.GraceEnded),
            subscription.Unlock(Now, MonthEnd),
            subscription.Cancel(Now),
            subscription.UndoCancel(),
        ];

        results.Should().AllSatisfy(result => result.Should().BeNull());
        subscription.EntitlementVersion.Should().Be(9);
    }

    [Theory]
    [InlineData(SubscriptionState.Incomplete, "MarkPastDue", SubscriptionState.PastDue)]
    [InlineData(SubscriptionState.Incomplete, "Recover", SubscriptionState.Active)]
    [InlineData(SubscriptionState.Incomplete, "EnterGrace", SubscriptionState.Grace)]
    [InlineData(SubscriptionState.Incomplete, "Unlock", SubscriptionState.Active)]
    [InlineData(SubscriptionState.Incomplete, "LockGraceEnded", SubscriptionState.Locked)]
    [InlineData(SubscriptionState.Trialing, "StartTrial", SubscriptionState.Trialing)]
    [InlineData(SubscriptionState.Trialing, "Recover", SubscriptionState.Active)]
    [InlineData(SubscriptionState.Trialing, "Cancel", SubscriptionState.Active)]
    [InlineData(SubscriptionState.Active, "Activate", SubscriptionState.Active)]
    [InlineData(SubscriptionState.Active, "EnterGrace", SubscriptionState.Grace)]
    [InlineData(SubscriptionState.Active, "LockGraceEnded", SubscriptionState.Locked)]
    [InlineData(SubscriptionState.Active, "LockCanceled", SubscriptionState.Locked)]
    [InlineData(SubscriptionState.Active, "LockContract", SubscriptionState.Locked)]
    [InlineData(SubscriptionState.Active, "Unlock", SubscriptionState.Active)]
    [InlineData(SubscriptionState.Active, "UndoCancel", SubscriptionState.Active)]
    [InlineData(SubscriptionState.PastDue, "Renew", SubscriptionState.Active)]
    [InlineData(SubscriptionState.PastDue, "MarkPastDue", SubscriptionState.PastDue)]
    [InlineData(SubscriptionState.Grace, "Recover", SubscriptionState.Active)]
    [InlineData(SubscriptionState.Grace, "MarkPastDue", SubscriptionState.PastDue)]
    [InlineData(SubscriptionState.Locked, "Activate", SubscriptionState.Active)]
    [InlineData(SubscriptionState.Locked, "Cancel", SubscriptionState.Active)]
    [InlineData(SubscriptionState.Locked, "Renew", SubscriptionState.Active)]
    [InlineData(SubscriptionState.Locked, "LockGraceEnded", SubscriptionState.Locked)]
    public void An_absent_edge_returns_a_conflict_and_changes_nothing(SubscriptionState from, string edge, SubscriptionState to)
    {
        var subscription = In(from);
        var version = subscription.EntitlementVersion;
        var access = subscription.AccessState;

        var error = Apply(subscription, edge);

        error.Should().NotBeNull();
        error.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        error.Message.Should().Be($"Subscription {subscription.Id} cannot move from {from} to {to}.");
        subscription.State.Should().Be(from);
        subscription.AccessState.Should().Be(access);
        subscription.EntitlementVersion.Should().Be(version);
    }

    [Fact]
    public void A_cancelling_subscription_cannot_cancel_again_or_renew()
    {
        var subscription = In(SubscriptionState.Active);
        subscription.Cancel(Now).Should().BeNull();

        subscription.Cancel(Now)?.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        subscription.Renew(MonthEnd.AddMonths(1))?.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        subscription.CancelAtPeriodEnd.Should().BeTrue();
        subscription.PeriodEnd.Should().Be(MonthEnd);
    }

    [Theory]
    [InlineData("StartTrial")]
    [InlineData("Activate")]
    [InlineData("Unlock")]
    public void A_period_that_ends_before_it_starts_is_refused_before_anything_moves(string edge)
    {
        var subscription = edge == "Unlock" ? In(SubscriptionState.Locked) : NewSubscription();
        var state = subscription.State;
        var version = subscription.EntitlementVersion;

        var error = edge switch
        {
            "StartTrial" => subscription.StartTrial(Now, Now),
            "Activate" => subscription.Activate(Now, Now),
            _ => subscription.Unlock(Now, Now.AddDays(-1)),
        };

        error.Should().NotBeNull();
        error.Code.Should().Be(SubscriptionErrorCodes.Validation);
        subscription.State.Should().Be(state);
        subscription.EntitlementVersion.Should().Be(version);
    }

    [Fact]
    public void ExtendTrial_moves_a_running_trials_end_out_and_bumps_the_entitlement_version()
    {
        var subscription = In(SubscriptionState.Trialing);
        var version = subscription.EntitlementVersion;

        subscription.ExtendTrial(Now.AddDays(21)).Should().BeNull();

        subscription.PeriodStart.Should().Be(Now);
        subscription.PeriodEnd.Should().Be(Now.AddDays(21));
        subscription.RenewalAt.Should().Be(Now.AddDays(21));
        subscription.EntitlementVersion.Should().Be(version + 1);
        subscription.State.Should().Be(SubscriptionState.Trialing);
    }

    [Theory]
    [InlineData(SubscriptionState.Incomplete)]
    [InlineData(SubscriptionState.Active)]
    [InlineData(SubscriptionState.Grace)]
    [InlineData(SubscriptionState.Locked)]
    public void ExtendTrial_outside_a_trial_is_an_absent_edge(SubscriptionState from)
    {
        var subscription = In(from);
        var version = subscription.EntitlementVersion;

        var error = subscription.ExtendTrial(Now.AddDays(60));

        error!.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        subscription.EntitlementVersion.Should().Be(version);
    }

    [Fact]
    public void ExtendTrial_to_an_earlier_end_is_refused()
    {
        var subscription = In(SubscriptionState.Trialing);

        subscription.ExtendTrial(Now.AddDays(1))!.Code.Should().Be(SubscriptionErrorCodes.Validation);

        subscription.PeriodEnd.Should().Be(Now.AddDays(14));
    }

    [Fact]
    public void ScheduleReview_sets_the_next_review_without_touching_the_entitlements()
    {
        var subscription = In(SubscriptionState.Active);
        var version = subscription.EntitlementVersion;

        subscription.ScheduleReview(Now.AddDays(3));

        subscription.RenewalAt.Should().Be(Now.AddDays(3));
        subscription.EntitlementVersion.Should().Be(version);
        subscription.PeriodEnd.Should().Be(MonthEnd);
    }

    [Theory]
    [InlineData(SubscriptionState.Incomplete, AccessState.Locked)]
    [InlineData(SubscriptionState.Trialing, AccessState.Full)]
    [InlineData(SubscriptionState.Active, AccessState.Full)]
    [InlineData(SubscriptionState.PastDue, AccessState.Full)]
    [InlineData(SubscriptionState.Grace, AccessState.Grace)]
    [InlineData(SubscriptionState.Locked, AccessState.Locked)]
    public void AccessFor_is_the_mapping_every_edge_applies(SubscriptionState state, AccessState access) =>
        Subscription.AccessFor(state).Should().Be(access);

    private static Subscription NewSubscription() =>
        new("subscriber-1", PlanId, priceId: null, PaymentProviders.Manual);

    private static void AssertState(Subscription subscription, SubscriptionState state, AccessState access, ProviderStatus providerStatus)
    {
        subscription.State.Should().Be(state);
        subscription.AccessState.Should().Be(access);
        subscription.ProviderStatus.Should().Be(providerStatus);
    }

    // Drives a new subscription along allowed edges to the wanted state.
    private static Subscription In(SubscriptionState state)
    {
        var subscription = NewSubscription();
        SubscriptionError?[] steps = state switch
        {
            SubscriptionState.Trialing => [subscription.StartTrial(Now, Now.AddDays(14))],
            SubscriptionState.Active => [subscription.Activate(Now, MonthEnd)],
            SubscriptionState.PastDue => [subscription.Activate(Now, MonthEnd), subscription.MarkPastDue()],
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

    private static SubscriptionError? Apply(Subscription subscription, string edge) => edge switch
    {
        "StartTrial" => subscription.StartTrial(Now, Now.AddDays(14)),
        "Activate" => subscription.Activate(Now, MonthEnd),
        "MarkPastDue" => subscription.MarkPastDue(),
        "Recover" => subscription.Recover(),
        "EnterGrace" => subscription.EnterGrace(Now.AddDays(7)),
        "LockGraceEnded" => subscription.Lock(LockReason.GraceEnded),
        "LockCanceled" => subscription.Lock(LockReason.CanceledAtPeriodEnd),
        "LockContract" => subscription.Lock(LockReason.ContractTermEnded),
        "Unlock" => subscription.Unlock(Now, MonthEnd),
        "Cancel" => subscription.Cancel(Now),
        "UndoCancel" => subscription.UndoCancel(),
        "Renew" => subscription.Renew(MonthEnd.AddMonths(1)),
        _ => throw new ArgumentOutOfRangeException(nameof(edge), edge, "Unknown edge."),
    };
}
