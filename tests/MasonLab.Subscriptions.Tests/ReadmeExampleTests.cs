using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Billing.Models;
using MasonLab.Subscriptions.Application.Billing.Services;
using MasonLab.Subscriptions.Application.Entitlements.Services;
using MasonLab.Subscriptions.Application.Lifecycle.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Tests;

/// <summary>The README's quick start, kept compiling and true.</summary>
public sealed class ReadmeExampleTests
{
    [Fact]
    public void The_quick_start_runs_as_written()
    {
        // --- README quick start ---
        var now = new DateTime(2027, 1, 31, 9, 0, 0, DateTimeKind.Utc);

        var pro = new Plan("Pro") { TrialDays = 14, GraceDays = 7 };
        var monthly = Price.Create(pro.Id, "USD", BillingInterval.Monthly, 29m).Value!;

        var subscription = new Subscription("org-42", pro.Id, monthly.Id);
        subscription.StartTrial(now, now.AddDays(pro.TrialDays));       // null: the edge exists
        subscription.Activate(now, BillingPeriods.End(now, BillingInterval.Monthly));

        var entitlements = EntitlementResolver.Resolve(
            plan: [EntitlementGrant.Feature("reports"), EntitlementGrant.Seats(5)],
            overrides: [],
            now: now);

        var due = SubscriptionSchedule.DueAction(subscription, openInvoiceDueAt: null, BillingDials.Defaults, now);
        // --- end ---

        subscription.State.Should().Be(SubscriptionState.Active);
        subscription.AccessState.Should().Be(AccessState.Full);
        subscription.PeriodEnd.Should().Be(new DateTime(2027, 2, 28, 9, 0, 0, DateTimeKind.Utc));
        entitlements.Allows("reports").Should().BeTrue();
        entitlements.SeatLimit.Should().Be(5);
        due.Should().BeNull();
        SubscriptionSchedule.NextReviewAt(subscription, null, BillingDials.Defaults).Should().Be(subscription.PeriodEnd.AddDays(-14));
        subscription.MarkPastDue().Should().BeNull();
        subscription.EnterGrace(now.AddDays(pro.GraceDays)).Should().BeNull();
        subscription.AccessState.Should().Be(AccessState.Grace);
    }
}
