using AwesomeAssertions;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Tests;

/// <summary>
/// The billing anchor: a restarted cycle anchors on its start, a renewal on the anchor's grid keeps it, and a period
/// that is not one interval long keeps an anchor whose grid holds its end.
/// </summary>
public class SubscriptionAnchorTests
{
    private static readonly DateTime January31 = new(2027, 1, 31, 9, 30, 0, DateTimeKind.Utc);

    [Fact]
    public void A_new_subscription_has_no_anchor_until_its_first_cycle()
    {
        var subscription = NewSubscription();

        subscription.BillingAnchor.Should().BeNull();
        subscription.StartTrial(January31, January31.AddDays(14)).Should().BeNull();
        subscription.BillingAnchor.Should().BeNull("a trial is not a billing cycle");
    }

    [Fact]
    public void Renewals_on_the_anchors_grid_keep_the_month_end_anchor()
    {
        var subscription = Active(January31, January31.AddMonths(1));

        subscription.Renew(new DateTime(2027, 3, 31, 9, 30, 0, DateTimeKind.Utc)).Should().BeNull();
        subscription.Renew(new DateTime(2027, 4, 30, 9, 30, 0, DateTimeKind.Utc)).Should().BeNull();

        subscription.BillingAnchor.Should().Be(January31);
    }

    [Fact]
    public void A_leap_day_anchor_survives_a_yearly_renewal_onto_28_February()
    {
        var leapDay = new DateTime(2028, 2, 29, 0, 0, 0, DateTimeKind.Utc);
        var subscription = Active(leapDay, leapDay.AddYears(1));

        subscription.Renew(new DateTime(2030, 2, 28, 0, 0, 0, DateTimeKind.Utc)).Should().BeNull();

        subscription.BillingAnchor.Should().Be(leapDay);
    }

    [Fact]
    public void A_paid_upgrade_re_anchors_on_the_day_its_cycle_restarts()
    {
        var subscription = Active(January31, January31.AddMonths(1));
        var upgradeDay = new DateTime(2027, 2, 15, 14, 0, 0, DateTimeKind.Utc);

        subscription.RestartCycle(upgradeDay, upgradeDay.AddYears(1)).Should().BeNull();

        subscription.BillingAnchor.Should().Be(upgradeDay);
    }

    [Fact]
    public void An_unlock_re_anchors_on_its_start()
    {
        var subscription = NewSubscription();
        subscription.StartTrial(January31, January31.AddDays(14)).Should().BeNull();
        subscription.EnterGrace(January31.AddDays(21)).Should().BeNull();
        subscription.Lock(LockReason.GraceEnded).Should().BeNull();
        var unlockedAt = new DateTime(2027, 3, 10, 8, 0, 0, DateTimeKind.Utc);

        subscription.Unlock(unlockedAt, unlockedAt.AddMonths(1)).Should().BeNull();

        subscription.BillingAnchor.Should().Be(unlockedAt);
    }

    [Fact]
    public void A_period_paid_late_keeps_the_anchor_whose_grid_holds_its_end()
    {
        var subscription = Active(January31, January31.AddMonths(1));
        subscription.MarkPastDue().Should().BeNull();
        subscription.EnterGrace(January31.AddDays(40)).Should().BeNull();

        // Paid on 5 March for the invoice that ends 31 March: the period is not one month long.
        subscription.Activate(new DateTime(2027, 3, 5, 0, 0, 0, DateTimeKind.Utc), new DateTime(2027, 3, 31, 9, 30, 0, DateTimeKind.Utc))
            .Should().BeNull();

        subscription.BillingAnchor.Should().Be(January31);
    }

    [Fact]
    public void A_renewal_off_the_grid_anchors_on_its_start()
    {
        var subscription = Active(January31, January31.AddMonths(1));
        var providerEnd = new DateTime(2027, 3, 28, 9, 30, 0, DateTimeKind.Utc);

        subscription.Renew(providerEnd).Should().BeNull();

        subscription.BillingAnchor.Should().Be(subscription.PeriodStart, "28 February to 28 March is one month from its start");
    }

    private static Subscription NewSubscription() =>
        new("subscriber-1", Guid.NewGuid(), Guid.NewGuid(), PaymentProviders.Manual);

    private static Subscription Active(DateTime start, DateTime end)
    {
        var subscription = NewSubscription();
        subscription.Activate(start, end).Should().BeNull();
        subscription.BillingAnchor.Should().Be(start);
        return subscription;
    }
}
