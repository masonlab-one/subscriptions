using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Invoices.Services;
using MasonLab.Subscriptions.Application.Lifecycle.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using MasonLab.Subscriptions.SharedKernel.Enums;
using Microsoft.EntityFrameworkCore;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Tests;

public sealed class SqliteScopingTests() : ScopingTests(new SqliteDatabase(ScopingTests.Model("sqlite")));

public sealed class PostgresScopingTests() : ScopingTests(new PostgresDatabase(ScopingTests.Model("postgres", "jsonb")));

public sealed class SqlServerScopingTests() : ScopingTests(new SqlServerDatabase(ScopingTests.Model("sqlserver")));

#if MYSQL
public sealed class MySqlScopingTests() : ScopingTests(new MySqlDatabase(ScopingTests.Model("mysql")));
#endif

#if ORACLE
public sealed class OracleScopingTests() : ScopingTests(new OracleDatabase(OracleDatabase.Fresh() with { Naming = ColumnNaming.SnakeCase, Scoped = true }));
#endif

/// <summary>Snake_case columns round-trip on every database, and the subscriber filter scopes reads but not the sweep.</summary>
public abstract class ScopingTests(TestDatabase database) : IAsyncDisposable
{
    private static readonly DateTime Jan31 = new(2027, 1, 31, 9, 0, 0, DateTimeKind.Utc);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TestModel Model(string name, string? json = null) =>
        new(name + "-scoped", json, Naming: ColumnNaming.SnakeCase, Scoped: true);

    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return database.DisposeAsync();
    }

    [Fact]
    public void Columns_are_snake_case()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        using var context = database.CreateDbContext();
        var subscription = context.Model.FindEntityType(typeof(Subscription))!;

        subscription.FindProperty(nameof(Subscription.SubscriberId))!.GetColumnName().Should().Be("subscriber_id");
        subscription.FindProperty(nameof(Subscription.IntroPriceId))!.GetColumnName().Should().Be("intro_price_id");
        subscription.FindProperty("_plansHeld")!.GetColumnName().Should().Be("plans_held");
        subscription.FindProperty(SubscriptionModelBuilderExtensions.ClaimedUntilProperty)!.GetColumnName().Should().Be("claimed_until");
        context.Model.FindEntityType(typeof(Invoice))!.FindProperty(nameof(Invoice.CreatedBy))!.GetColumnName().Should().Be("created_by");
    }

    [Fact]
    public async Task The_filter_shows_only_the_current_subscriber_and_the_sweep_sees_everyone()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var plan = new Plan("Pro");
        var price = Price.Create(plan.Id, "USD", BillingInterval.Monthly, 9m).Value!;
        await using (var context = database.CreateDbContext())
        {
            context.AddRange(plan, price);
            foreach (var subscriber in new[] { "org:a", "org:b" })
            {
                var subscription = new Subscription(subscriber, plan.Id, price.Id);
                var invoice = ManualBilling.InvoiceFirstPeriod(subscription, plan, price, Jan31, 7).Value!;
                invoice.AssignNumber(subscriber + "-1").Should().BeNull();
                subscription.ScheduleReview(Jan31);
                context.AddRange(subscription, invoice);
            }

            await context.SaveChangesAsync(Ct);
        }

        await using (var scoped = database.CreateDbContext())
        {
            scoped.CurrentSubscriber = "org:a";
            (await scoped.Set<Subscription>().Select(s => s.SubscriberId).ToListAsync(Ct)).Should().Equal("org:a");
            (await scoped.Set<Invoice>().Select(i => i.SubscriberId).ToListAsync(Ct)).Should().Equal("org:a");
            (await scoped.Set<Subscription>().IgnoreQueryFilters([SubscriptionModelBuilderExtensions.SubscriberFilterName]).CountAsync(Ct))
                .Should().Be(2);

            var claimed = await scoped.ClaimDueAsync(Jan31.AddHours(1), TimeSpan.FromMinutes(5), 10, Ct);
            claimed.Select(s => s.SubscriberId).Should().BeEquivalentTo(["org:a", "org:b"]);
        }

        await using (var everyone = database.CreateDbContext())
        {
            (await everyone.Set<Subscription>().CountAsync(Ct)).Should().Be(2);
        }
    }
}
