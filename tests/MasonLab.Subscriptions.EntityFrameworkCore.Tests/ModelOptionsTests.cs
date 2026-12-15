using AwesomeAssertions;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Tests;

/// <summary>The table prefix is optional: set, it goes in front of every table; unset, the names stay as they are.</summary>
public sealed class ModelOptionsTests
{
    [Theory]
    [InlineData(null, "plans", "subscriptions")]
    [InlineData("", "plans", "subscriptions")]
    [InlineData("billing_", "billing_plans", "billing_subscriptions")]
    public void The_table_prefix_applies_only_when_given(string? prefix, string plans, string subscriptions)
    {
        using var context = new BillingContext(
            new DbContextOptionsBuilder<BillingContext>()
                .UseSqlite("Data Source=:memory:")
                .ReplaceService<IModelCacheKeyFactory, VariantModelCacheKey>()
                .UseSubscriptions()
                .Options,
            new TestModel("prefix-" + (prefix ?? "null"), TablePrefix: prefix));

        context.Model.FindEntityType(typeof(Plan))!.GetTableName().Should().Be(plans);
        context.Model.FindEntityType(typeof(Subscription))!.GetTableName().Should().Be(subscriptions);
    }
}
