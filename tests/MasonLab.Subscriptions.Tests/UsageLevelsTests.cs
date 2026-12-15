using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Entitlements.Services;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Tests;

/// <summary>Usage levels against a limit, such as the seats, and the moment to alert.</summary>
public sealed class UsageLevelsTests
{
    [Theory]
    [InlineData(0, null, UsageLevel.Normal)]
    [InlineData(500, 0L, UsageLevel.Normal)]
    [InlineData(3, 5L, UsageLevel.Normal)]
    [InlineData(4, 5L, UsageLevel.Warning)]
    [InlineData(5, 5L, UsageLevel.Reached)]
    [InlineData(9, 5L, UsageLevel.Reached)]
    public void The_level_follows_the_share_of_the_limit(long used, long? limit, UsageLevel level) =>
        UsageLevels.Of(used, limit).Should().Be(level);

    [Fact]
    public void Rises_is_true_only_when_a_higher_level_is_entered()
    {
        UsageLevels.Rises(70, 80, 100).Should().BeTrue();
        UsageLevels.Rises(80, 90, 100).Should().BeFalse();
        UsageLevels.Rises(99, 100, 100).Should().BeTrue();
    }
}
