using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Billing.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Tests;

/// <summary>
/// Period ends counted from the cycle's anchor: a month-end anchor keeps its day across short months, a leap-day anchor
/// returns in leap years, and an upgrade re-anchors the renewals that follow.
/// </summary>
public sealed class BillingPeriodsTests
{
    private static readonly DateTime January31 = Utc(2027, 1, 31);

    [Fact]
    public void A_month_end_anchor_renews_on_each_months_last_day_and_back_to_the_31st()
    {
        DateTime[] ends = [Utc(2027, 2, 28), Utc(2027, 3, 31), Utc(2027, 4, 30), Utc(2027, 5, 31)];
        var start = January31;

        foreach (var expected in ends)
        {
            var end = BillingPeriods.End(January31, start, BillingInterval.Monthly);
            end.Should().Be(expected);
            start = end;
        }
    }

    [Fact]
    public void A_month_end_anchor_renews_on_29_February_in_a_leap_year()
    {
        var anchor = Utc(2028, 1, 31);

        BillingPeriods.End(anchor, anchor, BillingInterval.Monthly).Should().Be(Utc(2028, 2, 29));
        BillingPeriods.End(anchor, Utc(2028, 2, 29), BillingInterval.Monthly).Should().Be(Utc(2028, 3, 31));
    }

    [Fact]
    public void A_yearly_leap_day_anchor_renews_on_28_February_and_on_29_February_in_leap_years()
    {
        var leapDay = Utc(2028, 2, 29);

        BillingPeriods.End(leapDay, leapDay, BillingInterval.Yearly).Should().Be(Utc(2029, 2, 28));
        BillingPeriods.End(leapDay, Utc(2029, 2, 28), BillingInterval.Yearly).Should().Be(Utc(2030, 2, 28));
        BillingPeriods.End(leapDay, Utc(2031, 2, 28), BillingInterval.Yearly).Should().Be(Utc(2032, 2, 29));
    }

    [Fact]
    public void A_renewal_onto_a_yearly_price_counts_its_year_from_the_anchor()
    {
        BillingPeriods.End(January31, Utc(2027, 2, 28), BillingInterval.Yearly).Should().Be(Utc(2028, 2, 29));
    }

    [Fact]
    public void Without_an_anchor_or_off_its_grid_a_period_counts_from_its_start()
    {
        var start = Utc(2027, 3, 15);

        BillingPeriods.End(null, start, BillingInterval.Monthly).Should().Be(Utc(2027, 4, 15));
        BillingPeriods.End(January31, start, BillingInterval.Monthly).Should().Be(Utc(2027, 4, 15));
        BillingPeriods.End(Utc(2027, 6, 30), start, BillingInterval.Monthly).Should().Be(Utc(2027, 4, 15), "an anchor after the start is ignored");
    }

    [Fact]
    public void A_start_read_back_at_another_precision_stays_on_the_anchors_grid()
    {
        var anchor = January31.AddTicks(1234567);
        var start = Utc(2027, 2, 28).AddMilliseconds(123);

        BillingPeriods.End(anchor, start, BillingInterval.Monthly).Should().Be(Utc(2027, 3, 31).AddTicks(1234567));
    }

    [Fact]
    public void The_engines_renewals_keep_the_31st_until_an_upgrade_re_anchors_them()
    {
        var subscription = new Subscription("subscriber-1", Guid.NewGuid(), Guid.NewGuid(), PaymentProviders.Manual);
        subscription.Activate(January31, BillingPeriods.End(January31, BillingInterval.Monthly)).Should().BeNull();
        RenewOnce(subscription).Should().Be(Utc(2027, 3, 31));
        RenewOnce(subscription).Should().Be(Utc(2027, 4, 30));

        var upgradeDay = Utc(2027, 4, 10);
        subscription.RestartCycle(upgradeDay, BillingPeriods.End(upgradeDay, BillingInterval.Monthly)).Should().BeNull();
        subscription.PeriodEnd.Should().Be(Utc(2027, 5, 10));
        RenewOnce(subscription).Should().Be(Utc(2027, 6, 10), "the upgrade moved the anchor to its own day");
    }

    [Fact]
    public void The_one_argument_end_anchors_a_fresh_cycle_on_its_start()
    {
        BillingPeriods.End(January31, BillingInterval.Monthly).Should().Be(Utc(2027, 2, 28));
        BillingPeriods.End(Utc(2027, 3, 10), BillingInterval.Yearly).Should().Be(Utc(2028, 3, 10));
    }

    private static DateTime RenewOnce(Subscription subscription)
    {
        var end = BillingPeriods.End(subscription.BillingAnchor, subscription.PeriodEnd, BillingInterval.Monthly);
        subscription.Renew(end).Should().BeNull();
        return subscription.PeriodEnd;
    }

    private static DateTime Utc(int year, int month, int day) => new(year, month, day, 9, 30, 0, DateTimeKind.Utc);
}
