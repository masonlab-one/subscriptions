using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Entitlements.Models;
using MasonLab.Subscriptions.Application.Entitlements.Services;
using MasonLab.Subscriptions.Domain.ValueObjects;

namespace MasonLab.Subscriptions.Tests;

/// <summary>The plan's grants, the price's seat scale, add-ons and overrides combine into one entitlement set.</summary>
public sealed class EntitlementResolverTests
{
    private static readonly DateTime Now = new(2027, 3, 10, 12, 0, 0, DateTimeKind.Utc);

    private static readonly EntitlementGrant[] Pro =
    [
        EntitlementGrant.Feature("reports"),
        EntitlementGrant.Seats(5),
    ];

    [Fact]
    public void The_plan_alone_sets_features_and_seats()
    {
        var set = EntitlementResolver.Resolve(Pro, [], Now, baseline: ["profile"]);

        set.Unrestricted.Should().BeFalse();
        set.Features.Should().Equal("profile", "reports");
        set.Allows("reports").Should().BeTrue();
        set.Allows("exports").Should().BeFalse();
        set.SeatLimit.Should().Be(5);
    }

    [Fact]
    public void No_seat_grant_means_no_seat_limit()
    {
        EntitlementResolver.Resolve([EntitlementGrant.Feature("reports")], [], Now).SeatLimit.Should().BeNull();
    }

    [Fact]
    public void Add_ons_and_overrides_add_seats_to_a_limit_the_plan_sets()
    {
        var set = EntitlementResolver.Resolve(Pro, [EntitlementGrant.Seats(3)], Now, addOns: [EntitlementGrant.Seats(2), EntitlementGrant.Feature("exports")]);

        set.SeatLimit.Should().Be(10);
        set.Allows("exports").Should().BeTrue();
    }

    [Fact]
    public void Overrides_add_features_and_seats_and_lapse_when_they_expire()
    {
        EntitlementGrant[] overrides =
        [
            EntitlementGrant.Feature("exports"),
            EntitlementGrant.Feature("beta") with { ExpiresAt = Now.AddDays(1) },
            EntitlementGrant.Seats(10) with { ExpiresAt = Now.AddDays(-1) },
        ];

        var set = EntitlementResolver.Resolve(Pro, overrides, Now);

        set.Allows("exports").Should().BeTrue();
        set.Allows("beta").Should().BeTrue();
        set.SeatLimit.Should().Be(5, "the seat override has expired");
        EntitlementResolver.NextExpiry(overrides, Now).Should().Be(Now.AddDays(1));
        EntitlementResolver.OverrideVersion(overrides, Now).Should().Be(4);
    }

    [Fact]
    public void Seats_bought_through_the_price_replace_the_plans_seat_grant()
    {
        var set = EntitlementResolver.Resolve(Pro, [], Now, scales: [new PlanScale(PlanScale.SeatsKey, 12)]);

        set.SeatLimit.Should().Be(12);
    }

    [Fact]
    public void Scales_other_than_seats_are_left_to_the_caller()
    {
        var set = EntitlementResolver.Resolve(Pro, [], Now, scales: [new PlanScale("api-calls", 4_000)]);

        set.SeatLimit.Should().Be(5);
    }

    [Fact]
    public void All_and_None_are_the_two_extremes()
    {
        EntitlementSet.All.Allows("anything").Should().BeTrue();
        EntitlementSet.None.Allows("anything").Should().BeFalse();
        EntitlementSet.None.SeatLimit.Should().Be(0);
    }
}
