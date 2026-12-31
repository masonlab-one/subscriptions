using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.Dashboard.Data;
using MasonLab.Subscriptions.Dashboard.Data.Models;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Tests;
using MasonLab.Subscriptions.Hosting.Application.Services;
using MasonLab.Subscriptions.Infrastructure.Payments;
using MasonLab.Subscriptions.Infrastructure.Payments.Manual;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;

namespace MasonLab.Subscriptions.Dashboard.Tests;

public sealed class SqliteDashboardDataTests() : DashboardDataTests(new SqliteDatabase());

public sealed class PostgresDashboardDataTests() : DashboardDataTests(new PostgresDatabase());

public sealed class SqlServerDashboardDataTests() : DashboardDataTests(new SqlServerDatabase());

#if MYSQL
public sealed class MySqlDashboardDataTests() : DashboardDataTests(new MySqlDatabase());
#endif

#if ORACLE
public sealed class OracleDashboardDataTests() : DashboardDataTests(new OracleDatabase());
#endif

/// <summary>The dashboard's queries translate on every database and count what the tables hold.</summary>
public abstract class DashboardDataTests(TestDatabase database) : IAsyncDisposable
{
    private static readonly DateTime Now = new(2027, 1, 10, 12, 0, 0, DateTimeKind.Utc);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return database.DisposeAsync();
    }

    [Fact]
    public async Task The_overview_counts_states_trials_renewals_webhooks_and_disputes()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var data = await SeedAsync();

        var overview = await data.OverviewAsync(Ct);

        overview.States.Should().BeEquivalentTo(new Dictionary<string, int>
        {
            ["Active"] = 1,
            ["PastDue"] = 1,
            ["Trialing"] = 1,
            ["Locked"] = 1,
        });
        overview.TrialsEndingInSevenDays.Should().Be(1);
        overview.RenewalsNextFourteenDays.Should().HaveCount(14);
        overview.RenewalsNextFourteenDays.Single(d => d.Day == new DateOnly(2027, 1, 13)).Count.Should().Be(1);
        overview.WebhooksLastSevenDays.Should().HaveCount(7);
        overview.WebhooksLastSevenDays.Sum(d => d.Count).Should().Be(3);
        overview.WebhooksFailed.Should().Be(1);
        overview.WebhooksUnmatched.Should().Be(1);
        overview.Disputed.Should().ContainSingle().Which.Name.Should().Be("Acme Labs");
        overview.PausedProviders.Should().ContainSingle().Which.Name.Should().Be(PaymentProviders.Manual);
    }

    [Fact]
    public async Task Subscribers_filter_by_state_provider_and_name_and_say_what_comes_next()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var data = await SeedAsync();

        var pastDue = await data.SubscribersAsync(new ListQuery("PastDue", null, null, 1), Ct);
        var polar = await data.SubscribersAsync(new ListQuery(null, PaymentProviders.Polar, null, 1), Ct);
        var byName = await data.SubscribersAsync(new ListQuery(null, null, "acme labs", 1), Ct);
        var byId = await data.SubscribersAsync(new ListQuery(null, null, "fjord", 1), Ct);

        pastDue.Total.Should().Be(1);
        pastDue.Counts.Values.Sum().Should().Be(4, "the counts ignore the tab, so every tab shows its number");
        pastDue.Items.Single().Should().Match<SubscriberRow>(r => r.SubscriberId == "harbor" && r.Next == "PaymentRetrying");
        polar.Items.Select(r => r.SubscriberId).Should().BeEquivalentTo("harbor", "kestrel", "fjord");
        byName.Items.Should().ContainSingle().Which.Should().Match<SubscriberRow>(r => r.SubscriberId == "acme" && r.Name == "Acme Labs" && r.Next == "Renews");
        byId.Items.Should().ContainSingle().Which.Should().Match<SubscriberRow>(r => r.Name == null && r.Next == "NoAccess");
    }

    [Fact]
    public async Task One_subscriber_shows_its_period_provider_ids_invoices_and_payments()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var data = await SeedAsync();
        var acme = (await data.SubscribersAsync(new ListQuery(null, null, "acme", 1), Ct)).Items.Single();

        var detail = await data.SubscriberAsync(acme.Id, Ct);
        var missing = await data.SubscriberAsync(Guid.NewGuid(), Ct);

        detail!.ProviderCustomerId.Should().Be("cus_1");
        detail.ProviderSubscriptionId.Should().Be("sub_1");
        detail.Invoices.Should().HaveCount(2);
        detail.Payments.Select(p => p.Status).Should().BeEquivalentTo("Received", "Disputed");
        missing.Should().BeNull();
    }

    [Fact]
    public async Task Invoices_and_payments_count_by_status_and_overdue_is_open_past_its_due_date()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var data = await SeedAsync();

        var overdue = await data.InvoicesAsync(new ListQuery("Overdue", null, null, 1), Ct);
        var byNumber = await data.InvoicesAsync(new ListQuery(null, null, "INV-3", 1), Ct);
        var disputed = await data.PaymentsAsync(new ListQuery("Disputed", null, null, 1), Ct);

        overdue.Counts.Should().BeEquivalentTo(new Dictionary<string, int> { ["Open"] = 2, ["Paid"] = 2, ["Void"] = 1, ["Overdue"] = 1 });
        overdue.Items.Should().ContainSingle().Which.Should().Match<InvoiceRow>(i => i.Status == "Overdue" && i.SubscriberId == "harbor");
        byNumber.Items.Should().ContainSingle().Which.Number.Should().Be("INV-3");
        disputed.Items.Should().ContainSingle().Which.Should().Match<PaymentRow>(p => p.Name == "Acme Labs" && p.InvoiceNumber == "INV-2");
        disputed.Counts.Should().BeEquivalentTo(new Dictionary<string, int> { ["Received"] = 1, ["Disputed"] = 1 });
    }

    [Fact]
    public async Task Webhooks_show_the_ones_to_check_first_and_one_event_with_its_body()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var data = await SeedAsync();

        var toCheck = await data.WebhooksAsync(new ListQuery(null, null, null, 1), Ct);
        var all = await data.WebhooksAsync(new ListQuery("All", null, null, 1), Ct);
        var failed = toCheck.List.Items.Single(e => e.Outcome == "Failed");
        var detail = await data.WebhookAsync(failed.Id, Ct);

        toCheck.List.Total.Should().Be(2);
        all.List.Total.Should().Be(3);
        toCheck.LastSevenDays.Should().HaveCount(7);
        detail!.Payload.Should().Contain("evt_failed");
        detail.Event.NextAttemptAt.Should().Be(Now.AddMinutes(5));
        (await data.WebhookAsync(Guid.NewGuid(), Ct)).Should().BeNull();
    }

    [Fact]
    public async Task Providers_list_each_installed_one_with_its_roles_and_whether_it_is_paused()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var data = await SeedAsync();

        var providers = await data.ProvidersAsync(Ct);

        var manual = providers.Should().ContainSingle().Which;
        manual.Name.Should().Be(PaymentProviders.Manual);
        manual.Roles.Should().Equal("Refund");
        manual.PausedReason.Should().Be("Bank is closed.");
        manual.ActiveSubscriptions.Should().Be(0);
    }

    [Fact]
    public async Task Counts_read_on_their_own_match_the_counts_of_each_list_and_known_counts_are_kept()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var data = await SeedAsync();
        var polar = new ListQuery("PastDue", PaymentProviders.Polar, null, 2);

        (await data.CountsAsync(DashboardList.Subscribers, polar, Ct)).Should()
            .BeEquivalentTo((await data.SubscribersAsync(polar, Ct)).Counts);
        (await data.CountsAsync(DashboardList.Invoices, polar, Ct)).Should()
            .BeEquivalentTo((await data.InvoicesAsync(polar, Ct)).Counts);
        (await data.CountsAsync(DashboardList.Payments, ListQuery(), Ct)).Should()
            .BeEquivalentTo((await data.PaymentsAsync(ListQuery(), Ct)).Counts);
        (await data.CountsAsync(DashboardList.Webhooks, ListQuery(), Ct)).Should()
            .BeEquivalentTo((await data.WebhooksAsync(ListQuery(), Ct)).List.Counts);

        var known = new Dictionary<string, int> { ["Active"] = 99 };
        var page = await data.SubscribersAsync(ListQuery() with { Counts = known, CountsAsOf = Now.AddMinutes(-1) }, Ct);
        page.Counts.Should().BeSameAs(known);
        page.CountsAsOf.Should().Be(Now.AddMinutes(-1));
        page.Total.Should().Be(4);

        static ListQuery ListQuery() => new(null, null, null, 1);
    }

    private async Task<IDashboardData> SeedAsync()
    {
        var plan = new Plan("Team");
        var price = Price.Create(plan.Id, "USD", BillingInterval.Monthly, 49m).Value!;
        var acme = Subscription(price, "acme", PaymentProviders.Stripe, Now.AddDays(3));
        acme.BindProvider(PaymentProviders.Stripe, "cus_1", "sub_1");
        var harbor = Subscription(price, "harbor", PaymentProviders.Polar, Now.AddDays(20));
        harbor.MarkPastDue();
        var kestrel = new Subscription("kestrel", plan.Id, price.Id, PaymentProviders.Polar);
        kestrel.StartTrial(Now.AddDays(-12), Now.AddDays(2));
        var fjord = Subscription(price, "fjord", PaymentProviders.Polar, Now.AddDays(10));
        fjord.MarkPastDue();
        fjord.EnterGrace(Now.AddDays(-1));
        fjord.Lock(LockReason.GraceEnded);

        var paid1 = Invoice(acme, 1, Now.AddDays(-40));
        var paid2 = Invoice(acme, 2, Now.AddDays(-10));
        var overdue = Invoice(harbor, 3, Now.AddDays(-20));
        var open = Invoice(harbor, 4, Now.AddDays(-1));
        var voided = Invoice(fjord, 5, Now.AddDays(-30));
        voided.Void();
        var received = Payment.Record(paid1, PaymentProviders.Stripe, "Card", 49m, "ch_1", Now.AddDays(-40), 0m).Value!;
        var disputed = Payment.Record(paid2, PaymentProviders.Stripe, "Card", 49m, "ch_2", Now.AddDays(-10), 0m).Value!;
        paid1.MarkPaid(Now.AddDays(-40));
        paid2.MarkPaid(Now.AddDays(-10));
        disputed.MarkDisputed(Now.AddDays(-1));

        await using (var context = database.CreateDbContext())
        {
            context.AddRange(plan, price, acme, harbor, kestrel, fjord, paid1, paid2, overdue, open, voided, received, disputed);
            context.AddRange(
                Webhook("evt_applied", WebhookOutcome.Applied, Now.AddHours(-3)),
                Webhook("evt_failed", WebhookOutcome.Failed, Now.AddHours(-2), Now.AddMinutes(5)),
                Webhook("evt_unmatched", WebhookOutcome.Unmatched, Now.AddDays(-2)));
            await context.SaveChangesAsync(Ct);
        }

        var health = new ProviderHealth(TimeSpan.FromMinutes(5));
        health.Report(PaymentProviders.Manual, SubscriptionError.ProviderUnavailable("Bank is closed."), Now);
        var services = new ServiceCollection()
            .AddSingleton<ISubscriberNames>(new Names())
            .AddSingleton(new PaymentProviderRegistry([new ManualPaymentProvider()]))
            .AddSingleton(health)
            .BuildServiceProvider();
        return new EfDashboardData<BillingContext>(database, new FixedTime(Now), services);
    }

    private static Subscription Subscription(Price price, string id, string provider, DateTime periodEnd)
    {
        var subscription = new Subscription(id, price.PlanId, price.Id, provider);
        subscription.Activate(periodEnd.AddMonths(-1), periodEnd);
        return subscription;
    }

    private static Invoice Invoice(Subscription subscription, int number, DateTime issuedAt)
    {
        var line = new InvoiceLine(InvoiceLineKind.Charge, "Team plan", 1, 49m, 49m);
        var invoice = Domain.Entities.Invoice.Issue(
            subscription.SubscriberId, subscription.Id, "USD", [line], issuedAt, issuedAt.AddDays(14), issuedAt, issuedAt.AddMonths(1)).Value!;
        invoice.AssignNumber($"INV-{number}");
        return invoice;
    }

    private static PaymentWebhookEvent Webhook(string id, WebhookOutcome outcome, DateTime at, DateTime? next = null) => new()
    {
        Provider = PaymentProviders.Polar,
        ProviderEventId = id,
        EventType = "order.paid",
        Payload = $$"""{"id":"{{id}}"}""",
        ReceivedAt = at,
        Attempts = 1,
        Outcome = outcome,
        NextAttemptAt = next,
    };

    private sealed class Names : ISubscriberNames
    {
        public Task<IReadOnlyDictionary<string, string>> NamesAsync(IReadOnlyCollection<string> subscriberIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(
                subscriberIds.Contains("acme") ? new Dictionary<string, string> { ["acme"] = "Acme Labs" } : []);

        public Task<IReadOnlyCollection<string>> SearchAsync(string text, int limit, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyCollection<string>>("Acme Labs".Contains(text, StringComparison.OrdinalIgnoreCase) ? ["acme"] : []);
    }

    private sealed class FixedTime(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now);
    }
}
