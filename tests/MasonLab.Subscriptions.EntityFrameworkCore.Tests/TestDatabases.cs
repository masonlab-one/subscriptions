using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Configurations;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Tests;

/// <summary>How a test maps the model: the JSON column type, and an app's own additions after ApplySubscriptionModel.</summary>
/// <param name="Name">Keys EF Core's model cache, so each variant builds its own model.</param>
/// <param name="JsonColumnType">Passed to <see cref="SubscriptionModelOptions.JsonColumnType"/>.</param>
/// <param name="Extra">What the app maps on top, such as a database's own concurrency token.</param>
/// <param name="TablePrefix">Passed to <see cref="SubscriptionModelOptions.TablePrefix"/>.</param>
/// <param name="Naming">Passed to <see cref="SubscriptionModelOptions.ColumnNaming"/>.</param>
/// <param name="Scoped">Adds a subscriber filter that reads <see cref="BillingContext.CurrentSubscriber"/>.</param>
public sealed record TestModel(
    string Name,
    string? JsonColumnType = null,
    Action<ModelBuilder>? Extra = null,
    string? TablePrefix = "billing_",
    ColumnNaming Naming = ColumnNaming.AsIs,
    bool Scoped = false);

public sealed class BillingContext(DbContextOptions<BillingContext> options, TestModel model) : DbContext(options)
{
    public TestModel Variant { get; } = model;

    /// <summary>The subscriber a scoped model shows; null shows every subscriber.</summary>
    public string? CurrentSubscriber { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplySubscriptionModel(o =>
        {
            o.TablePrefix = Variant.TablePrefix;
            o.JsonColumnType = Variant.JsonColumnType;
            o.ColumnNaming = Variant.Naming;
            if (Variant.Scoped)
            {
                o.SubscriberFilter = subscriberId => CurrentSubscriber == null || subscriberId == CurrentSubscriber;
            }
        });
        Variant.Extra?.Invoke(modelBuilder);
    }
}

internal sealed class VariantModelCacheKey : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime) =>
        (context.GetType(), context is BillingContext billing ? billing.Variant.Name : string.Empty, designTime);
}

/// <summary>A fresh database (or schema) the store tests run against, and a context factory over it.</summary>
public abstract class TestDatabase : IDbContextFactory<BillingContext>, IAsyncDisposable
{
    private readonly TestModel _model;
    private readonly object _gate = new();
    private bool _created;

    protected TestDatabase(string variable, TestModel model)
    {
        Variable = variable;
        _model = model;
        Server = variable is null ? null : Environment.GetEnvironmentVariable(variable);

        // In CI every provider's tests must run: a missing connection string fails them instead of skipping them.
        if (!Available && string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"CI=true but {variable} is not set.");
        }
    }

    /// <summary>The environment variable holding the server's connection string; null for an in-process database.</summary>
    public string? Variable { get; }

    protected string? Server { get; }

    protected string Unique { get; } = "subs_" + Guid.NewGuid().ToString("N")[..10];

    public bool Available => Variable is null || !string.IsNullOrWhiteSpace(Server);

    public string SkipReason => $"Set {Variable} to run these tests.";

    public BillingContext CreateDbContext()
    {
        var builder = new DbContextOptionsBuilder<BillingContext>()
            .ReplaceService<IModelCacheKeyFactory, VariantModelCacheKey>();
        Configure(builder);
        builder.AddInterceptors(new AuditInterceptor(TimeProvider.System));
        builder.UseSubscriptions();
        var context = new BillingContext(builder.Options, _model);
        lock (_gate)
        {
            if (!_created)
            {
                Create(context);
                _created = true;
            }
        }

        return context;
    }

    public Task<BillingContext> CreateDbContextAsync(CancellationToken cancellationToken = default) => Task.FromResult(CreateDbContext());

    public virtual async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        if (_created && Variable is not null)
        {
            await using var context = CreateDbContext();
            await DropAsync(context);
        }
    }

    protected virtual Task DropAsync(BillingContext context) => context.Database.EnsureDeletedAsync();

    protected abstract void Configure(DbContextOptionsBuilder builder);

    protected virtual void Create(BillingContext context) => context.Database.EnsureCreated();
}

public sealed class SqliteDatabase(TestModel? model = null) : TestDatabase(null!, model ?? new TestModel("sqlite"))
{
    private readonly SqliteConnection _connection = Open();

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _connection.DisposeAsync();
    }

    protected override void Configure(DbContextOptionsBuilder builder) => builder.UseSqlite(_connection);

    private static SqliteConnection Open()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        return connection;
    }
}

/// <summary>PostgreSQL from SUBSCRIPTIONS_TEST_POSTGRES (a server connection string); each fixture makes its own database.</summary>
public sealed class PostgresDatabase(TestModel? model = null)
    : TestDatabase("SUBSCRIPTIONS_TEST_POSTGRES", model ?? new TestModel("postgres", "jsonb"))
{
    protected override void Configure(DbContextOptionsBuilder builder) =>
        builder.UseNpgsql(new NpgsqlConnectionStringBuilder(Server) { Database = Unique }.ConnectionString);
}

/// <summary>SQL Server from SUBSCRIPTIONS_TEST_SQLSERVER; each fixture makes its own database.</summary>
public sealed class SqlServerDatabase(TestModel? model = null)
    : TestDatabase("SUBSCRIPTIONS_TEST_SQLSERVER", model ?? new TestModel("sqlserver"))
{
    protected override void Configure(DbContextOptionsBuilder builder) =>
        builder.UseSqlServer(new SqlConnectionStringBuilder(Server) { InitialCatalog = Unique }.ConnectionString);
}

#if MYSQL
/// <summary>MySQL from SUBSCRIPTIONS_TEST_MYSQL; each fixture makes its own database.</summary>
public sealed class MySqlDatabase(TestModel? model = null)
    : TestDatabase("SUBSCRIPTIONS_TEST_MYSQL", model ?? new TestModel("mysql"))
{
    protected override void Configure(DbContextOptionsBuilder builder) =>
        builder.UseMySQL(new MySql.Data.MySqlClient.MySqlConnectionStringBuilder(Server) { Database = Unique }.ConnectionString);
}
#endif

#if ORACLE
/// <summary>
/// Oracle from SUBSCRIPTIONS_TEST_ORACLE (a user's connection string). A user is a schema, so each fixture gets its own
/// table prefix in that schema instead of its own database, and drops nothing.
/// </summary>
public sealed class OracleDatabase(TestModel? model = null)
    : TestDatabase("SUBSCRIPTIONS_TEST_ORACLE", model ?? Fresh())
{
    // Tables of every fixture share the user's schema: a prefix of its own keeps them apart.
    public static TestModel Fresh()
    {
        var prefix = "t" + Guid.NewGuid().ToString("N")[..8] + "_";
        return new TestModel("oracle-" + prefix, TablePrefix: prefix);
    }

    protected override void Configure(DbContextOptionsBuilder builder) => builder.UseOracle(Server);

    // Dropping the database would drop the user: the prefixed tables are left for the throwaway CI container.
    protected override Task DropAsync(BillingContext context) => Task.CompletedTask;

    // The schema already exists (it is the user), so the tables are created into it directly.
    protected override void Create(BillingContext context) =>
        context.GetService<IRelationalDatabaseCreator>().CreateTables();
}
#endif
