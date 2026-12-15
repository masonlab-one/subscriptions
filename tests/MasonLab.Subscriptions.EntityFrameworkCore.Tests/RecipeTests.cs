using AwesomeAssertions;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using MasonLab.Subscriptions.SharedKernel.Enums;
using Microsoft.EntityFrameworkCore;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Tests;

/// <summary>The README's recipes: a database's own concurrency token in place of the portable revision, and SQL Server temporal tables.</summary>
public static class Recipes
{
    // PostgreSQL: a uint row version maps to the xmin system column, which every UPDATE changes.
    public static readonly TestModel Xmin = new("postgres-xmin", "jsonb", Extra: model =>
        model.Entity<Subscription>().Property<uint>("Version").IsRowVersion());

    // SQL Server: a rowversion column, set by the server on every write.
    public static readonly TestModel RowVersion = new("sqlserver-rowversion", Extra: model =>
        model.Entity<Subscription>().Property<byte[]>("RowVersion").IsRowVersion());

    // SQL Server only: system-versioned history of every subscription change. The period columns need their own names,
    // since EF's defaults (PeriodStart, PeriodEnd) are the subscription's billing period.
    public static readonly TestModel Temporal = new("sqlserver-temporal", Extra: model =>
        model.Entity<Subscription>().ToTable(table => table.IsTemporal(history =>
        {
            history.HasPeriodStart("ValidFrom");
            history.HasPeriodEnd("ValidTo");
        })));
}

public sealed class PostgresXminTests() : OwnTokenTests(new PostgresDatabase(Recipes.Xmin));

public sealed class SqlServerRowVersionTests() : OwnTokenTests(new SqlServerDatabase(Recipes.RowVersion));

/// <summary>With the database's own token mapped, the portable revision is dropped and, two writers still cannot both save.</summary>
public abstract class OwnTokenTests(TestDatabase database) : IAsyncDisposable
{
    private static readonly DateTime Jan31 = new(2027, 1, 31, 9, 0, 0, DateTimeKind.Utc);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return database.DisposeAsync();
    }

    [Fact]
    public async Task The_databases_own_token_replaces_the_revision()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var plan = new Plan("Pro");
        var subscription = new Subscription("org-42", plan.Id, null);
        await using (var context = database.CreateDbContext())
        {
            context.Model.FindEntityType(typeof(Subscription))!.FindProperty(SubscriptionModelBuilderExtensions.RevisionProperty).Should().BeNull();
            context.AddRange(plan, subscription);
            await context.SaveChangesAsync(Ct);
        }

        await using var first = database.CreateDbContext();
        await using var second = database.CreateDbContext();
        var mine = await first.Set<Subscription>().SingleAsync(s => s.Id == subscription.Id, Ct);
        var theirs = await second.Set<Subscription>().SingleAsync(s => s.Id == subscription.Id, Ct);

        mine.Activate(Jan31, Jan31.AddMonths(1)).Should().BeNull();
        await first.SaveChangesAsync(Ct);
        mine.Cancel(Jan31).Should().BeNull();
        await first.SaveChangesAsync(Ct);
        theirs.StartTrial(Jan31, Jan31.AddDays(14)).Should().BeNull();

        await FluentActions.Awaiting(() => second.SaveChangesAsync(Ct)).Should().ThrowAsync<DbUpdateConcurrencyException>();
    }
}

public sealed class SqlServerTemporalTests : IAsyncDisposable
{
    private static readonly DateTime Jan31 = new(2027, 1, 31, 9, 0, 0, DateTimeKind.Utc);

    private readonly SqlServerDatabase _database = new(Recipes.Temporal);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task Every_subscription_change_is_kept_in_history()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        var plan = new Plan("Pro");
        var subscription = new Subscription("org-42", plan.Id, null);
        await using (var context = _database.CreateDbContext())
        {
            context.AddRange(plan, subscription);
            await context.SaveChangesAsync(Ct);
            subscription.Activate(Jan31, Jan31.AddMonths(1)).Should().BeNull();
            await context.SaveChangesAsync(Ct);
        }

        await using var reader = _database.CreateDbContext();
        var versions = await reader.Set<Subscription>().TemporalAll().Where(s => s.Id == subscription.Id).ToListAsync(Ct);

        versions.Select(s => s.State).Should().BeEquivalentTo([SubscriptionState.Incomplete, SubscriptionState.Active]);
    }
}
