using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Billing.Models;
using MasonLab.Subscriptions.Application.Lifecycle.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Tests;

/// <summary>Which time-driven action is due, and when the sweep should look next.</summary>
public sealed class SubscriptionScheduleTests
{
    private static readonly DateTime Start = new(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime End = new(2027, 4, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly BillingDials Dials = BillingDials.Defaults;

    [Fact]
    public void A_trial_reminds_before_it_ends_and_the_end_wins_once_due()
    {
        var subscription = NewSubscription();
        subscription.StartTrial(Start, End).Should().BeNull();

        SubscriptionSchedule.DueAction(subscription, null, Dials, End.AddDays(-4)).Should().BeNull();
        SubscriptionSchedule.DueAction(subscription, null, Dials, End.AddDays(-3)).Should().Be(SubscriptionAction.TrialEnding);
        SubscriptionSchedule.DueAction(subscription, null, Dials, End).Should().Be(SubscriptionAction.TrialEnd);
        SubscriptionSchedule.NextReviewAt(subscription, null, Dials).Should().Be(End.AddDays(-3));
        SubscriptionSchedule.NextReviewAt(subscription, null, Dials, SubscriptionAction.TrialEnding).Should().Be(End);
    }

    [Fact]
    public void An_active_priced_subscription_renews_after_a_renewal_notice()
    {
        var subscription = NewSubscription(Guid.NewGuid());
        subscription.Activate(Start, End).Should().BeNull();

        SubscriptionSchedule.DueAt(SubscriptionAction.RenewalUpcoming, subscription, null, Dials).Should().Be(End.AddDays(-14));
        SubscriptionSchedule.DueAction(subscription, null, Dials, End).Should().Be(SubscriptionAction.Renewal);
    }

    [Fact]
    public void An_open_invoice_makes_the_subscription_overdue_after_the_overdue_days()
    {
        var subscription = NewSubscription();
        subscription.Activate(Start, End).Should().BeNull();
        var dueAt = Start.AddDays(2);

        SubscriptionSchedule.DueAction(subscription, dueAt, Dials, dueAt.AddDays(6)).Should().BeNull();
        SubscriptionSchedule.DueAction(subscription, dueAt, Dials, dueAt.AddDays(7)).Should().Be(SubscriptionAction.Overdue);
    }

    [Fact]
    public void A_cancelling_subscription_locks_at_its_period_end()
    {
        var subscription = NewSubscription();
        subscription.Activate(Start, End).Should().BeNull();
        subscription.Cancel(Start.AddDays(3)).Should().BeNull();

        SubscriptionSchedule.DueAction(subscription, null, Dials, End).Should().Be(SubscriptionAction.PeriodEndCancel);
    }

    [Fact]
    public void A_contract_term_end_comes_before_everything_else()
    {
        var subscription = NewSubscription();
        subscription.Activate(Start, End).Should().BeNull();
        subscription.SetContractTerm(End);

        SubscriptionSchedule.DueAction(subscription, null, Dials, End).Should().Be(SubscriptionAction.ContractTermEnd);
    }

    [Fact]
    public void A_locked_subscription_is_never_reviewed()
    {
        var subscription = NewSubscription();
        subscription.End().Should().BeNull();

        SubscriptionSchedule.NextReviewAt(subscription, null, Dials).Should().Be(SubscriptionSchedule.Never);
    }

    [Fact]
    public void Only_the_current_or_next_periods_invoices_count_as_open()
    {
        var subscription = NewSubscription();
        subscription.Activate(Start, End).Should().BeNull();

        SubscriptionSchedule.OpenInvoiceDueAt(subscription, [(Start.AddDays(10), Start.AddDays(10))]).Should().BeNull();
        SubscriptionSchedule.OpenInvoiceDueAt(subscription, [(End, End.AddDays(3)), (Start, Start.AddDays(2))])
            .Should().Be(Start.AddDays(2));
    }

    [Theory]
    [InlineData(SubscriptionAction.TrialEnding, true)]
    [InlineData(SubscriptionAction.GraceEnding, true)]
    [InlineData(SubscriptionAction.RenewalUpcoming, true)]
    [InlineData(SubscriptionAction.Renewal, false)]
    public void Reminders_change_nothing(SubscriptionAction action, bool reminder) =>
        SubscriptionSchedule.IsReminder(action).Should().Be(reminder);

    private static Subscription NewSubscription(Guid? priceId = null) => new("subscriber-1", Guid.NewGuid(), priceId);
}
