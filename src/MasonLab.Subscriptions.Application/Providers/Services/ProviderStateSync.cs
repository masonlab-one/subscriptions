using MasonLab.Subscriptions.Application.Billing.Services;
using MasonLab.Subscriptions.Application.Lifecycle.Services;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Providers.Services;

/// <summary>
/// Applies a provider's report of a subscription, without I/O. In <see cref="ProviderSyncMode.Reconciliation"/> only what
/// restores or keeps access is applied; the rest comes back as <see cref="ProviderSyncOutcome.Drift"/>.
/// </summary>
public static class ProviderStateSync
{
    /// <summary>Moves <paramref name="subscription"/> to follow <paramref name="state"/>.</summary>
    /// <param name="subscription">Your subscription the provider bills.</param>
    /// <param name="plan">Its plan, for the grace days an ended provider subscription leaves.</param>
    /// <param name="state">The provider's report, read fresh from the provider where it can be.</param>
    /// <param name="mode">An event applies everything; a reconciliation only what keeps access.</param>
    /// <param name="firstReport">The first report since the subscription was bound: its period is adopted.</param>
    /// <param name="paymentRefused">
    /// You hold an open invoice whose payment the provider refused: a paid-looking report then restores nothing, so your
    /// own overdue clock governs.
    /// </param>
    /// <param name="now">The instant an ended provider subscription's grace counts from.</param>
    /// <returns>What it did, or the refusal of a transition.</returns>
    public static Result<ProviderSyncOutcome> Apply(
        Subscription subscription,
        Plan plan,
        ProviderSubscriptionState state,
        ProviderSyncMode mode,
        bool firstReport,
        bool paymentRefused,
        DateTime now)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(state);

        var run = new Run(subscription, mode);
        if (state.Ended)
        {
            run.Degrade(() => End(subscription, plan, now));
        }
        else
        {
            switch (state.Status)
            {
                case ProviderStatus.Active:
                    FollowActive(run, subscription, state, firstReport, paymentRefused, now);
                    break;
                case ProviderStatus.PastDue when subscription.State == SubscriptionState.Active:
                    run.Degrade(subscription.MarkPastDue);
                    break;
                case ProviderStatus.Trialing when subscription.State == SubscriptionState.Incomplete:
                    run.Restore(() => subscription.StartTrial(state.PeriodStart, state.PeriodEnd));
                    break;
            }
        }

        return run.Result();
    }

    // The cancellation is withdrawn first, since a canceling subscription has no renewal to pay.
    private static void FollowActive(
        Run run, Subscription subscription, ProviderSubscriptionState state, bool firstReport, bool paymentRefused, DateTime now)
    {
        if (!state.CancelAtPeriodEnd && subscription is { State: SubscriptionState.Active, CancelAtPeriodEnd: true })
        {
            run.Restore(subscription.UndoCancel);
        }

        // A provider period equal to your own (at either precision) needs no new cycle.
        var samePeriod = BillingPeriods.IsSameBoundary(state.PeriodStart, subscription.PeriodStart)
            && BillingPeriods.IsSameBoundary(state.PeriodEnd, subscription.PeriodEnd);
        var align = firstReport && !samePeriod && !subscription.CancelAtPeriodEnd;
        var pay = !align
            && (subscription.State != SubscriptionState.Active || BillingPeriods.IsLater(state.PeriodEnd, subscription.PeriodEnd))
            && !subscription.CancelAtPeriodEnd;

        if ((align || pay) && paymentRefused)
        {
            // Held as drift, so the report is applied again once the refused invoice is voided.
            run.Hold();
        }
        else if (align)
        {
            run.Restore(() => SubscriptionLifecycle.AlignToProvider(subscription, state.PeriodStart, state.PeriodEnd));
        }
        else if (pay)
        {
            run.Restore(() => SubscriptionLifecycle.Pay(subscription, state.PeriodStart, state.PeriodEnd));
        }

        if (state.CancelAtPeriodEnd && subscription is { State: SubscriptionState.Active, CancelAtPeriodEnd: false })
        {
            run.Degrade(() => subscription.Cancel(now));
        }
    }

    // A provider that stopped billing leaves the subscriber the plan's grace on your clock, then the lock.
    private static SubscriptionError? End(Subscription subscription, Plan plan, DateTime now)
    {
        // A subscriber who cancelled chose to leave at the period end: no grace, the cancellation simply takes effect.
        if (subscription is { State: SubscriptionState.Active, CancelAtPeriodEnd: true })
        {
            return subscription.Lock(LockReason.CanceledAtPeriodEnd);
        }

        if (subscription.State == SubscriptionState.Active && subscription.MarkPastDue() is { } refused)
        {
            return refused;
        }

        return subscription.State is SubscriptionState.PastDue or SubscriptionState.Trialing
            ? SubscriptionLifecycle.EnterGrace(subscription, plan, now)
            : null;
    }

    // Every transition bumps the entitlement version, so a moved version is a change.
    private sealed class Run(Subscription subscription, ProviderSyncMode mode)
    {
        private bool _changed;
        private bool _drift;
        private SubscriptionError? _refused;

        public void Restore(Func<SubscriptionError?> transition) => Take(transition);

        public void Hold() => _drift = true;

        public void Degrade(Func<SubscriptionError?> transition)
        {
            if (mode == ProviderSyncMode.Reconciliation)
            {
                _drift = true;
                return;
            }

            Take(transition);
        }

        public Result<ProviderSyncOutcome> Result()
        {
            if (_refused is not null)
            {
                return SharedKernel.Results.Result.Failure<ProviderSyncOutcome>(_refused);
            }

            if (_drift)
            {
                return SharedKernel.Results.Result.Success(ProviderSyncOutcome.Drift);
            }

            return SharedKernel.Results.Result.Success(_changed ? ProviderSyncOutcome.Changed : ProviderSyncOutcome.Unchanged);
        }

        private void Take(Func<SubscriptionError?> transition)
        {
            if (_refused is not null)
            {
                return;
            }

            var version = subscription.EntitlementVersion;
            _refused = transition();
            _changed |= _refused is null && subscription.EntitlementVersion != version;
        }
    }
}
