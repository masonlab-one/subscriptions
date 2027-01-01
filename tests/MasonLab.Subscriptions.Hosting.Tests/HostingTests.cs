using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.Application.Invoices.Services;
using MasonLab.Subscriptions.Application.Lifecycle.Services;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Application.Providers.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using MasonLab.Subscriptions.EntityFrameworkCore.Tests;
using MasonLab.Subscriptions.Hosting.Application.Interfaces;
using MasonLab.Subscriptions.Hosting.Application.Models;
using MasonLab.Subscriptions.Hosting.Application.Services;
using MasonLab.Subscriptions.Hosting.Infrastructure.Extensions;
using MasonLab.Subscriptions.Hosting.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MasonLab.Subscriptions.Hosting.Tests;

public sealed class SqliteHostingTests() : HostingTests(new SqliteDatabase());

public sealed class PostgresHostingTests() : HostingTests(new PostgresDatabase());

public sealed class SqlServerHostingTests() : HostingTests(new SqlServerDatabase());

#if MYSQL
public sealed class MySqlHostingTests() : HostingTests(new MySqlDatabase());
#endif

#if ORACLE
public sealed class OracleHostingTests() : HostingTests(new OracleDatabase());
#endif

/// <summary>Webhooks, sweeps and reconciliation run end to end on each database.</summary>
public abstract class HostingTests : IAsyncDisposable
{
    private static readonly DateTime Start = new(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime End = new(2027, 4, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly TestDatabase _database;
    private readonly ManualTime _time = new(Start.AddHours(1));
    private readonly FakeProvider _provider = new();
    private readonly RecordingNotifier _notifier = new();
    private readonly RefundTally _refunds = new();
    private readonly ServiceProvider _services;

    protected HostingTests(TestDatabase database)
    {
        _database = database;
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<TimeProvider>(_time);
        services.AddSingleton<IDbContextFactory<BillingContext>>(database);
        services.AddSingleton<IPaymentProvider>(_provider);
        services.AddSingleton<ISubscriptionNotifier>(_notifier);
        services.AddSingleton(_refunds);
        services.AddSubscriptionHosting<BillingContext>(o => o.LostDisputePolicy = LostDisputePolicy.Lock)
            .AddEventConsumer<RefundCounter>();
        _services = services.BuildServiceProvider();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await _services.DisposeAsync();
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task A_delivery_is_stored_once_and_its_report_binds_and_activates_the_subscription()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        var (_, _, subscription) = await SeedAsync(PaymentProviders.Polar);
        _provider.Events["evt-1"] = Facts("sub_1");
        _provider.Subscriptions["sub_1"] = Report("sub_1", subscription.Id);

        (await ReceiveAsync("evt-1")).Value.Should().Be(WebhookReceipt.Accepted);
        (await ReceiveAsync("evt-1")).Value.Should().Be(WebhookReceipt.Duplicate);
        (await ReceiveAsync("evt-2", signature: "forged")).Error!.Code.Should().Be(SubscriptionErrorCodes.Unauthorized);

        (await Processor().ProcessDueAsync(Ct)).Should().Be(1);

        var row = await SingleWebhookAsync();
        (row.Outcome, row.Attempts, row.ProcessedAt, row.ClaimedUntil).Should().Be((WebhookOutcome.Applied, 1, _time.Now, (DateTime?)null));
        await using var context = _database.CreateDbContext();
        var stored = await context.Set<Subscription>().SingleAsync(Ct);
        (stored.State, stored.ProviderSubscriptionId, stored.PeriodEnd).Should().Be((SubscriptionState.Active, "sub_1", End));
        stored.RenewalAt.Should().BeBefore(End, "the renewal notice or the period end is the next review");
    }

    [Fact]
    public async Task An_unmatched_delivery_waits_for_staff_and_a_replay_applies_it()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        _provider.Events["evt-1"] = Facts("sub_9");
        _provider.Subscriptions["sub_9"] = Report("sub_9", Guid.NewGuid());
        await ReceiveAsync("evt-1");

        (await Processor().ProcessDueAsync(Ct)).Should().Be(1);
        var unmatched = await Inbox().ListAsync(WebhookOutcome.Unmatched, 0, 10, Ct);
        unmatched.Should().ContainSingle().Which.Error.Should().Contain("sub_9");

        var (_, _, subscription) = await SeedAsync(PaymentProviders.Polar);
        _provider.Subscriptions["sub_9"] = Report("sub_9", subscription.Id);
        (await Processor().ReplayAsync(unmatched[0].Id, Ct)).Should().BeTrue();
        (await Processor().ReplayAsync(unmatched[0].Id, Ct)).Should().BeFalse("it is pending, not unmatched");
        (await Processor().ProcessDueAsync(Ct)).Should().Be(1);

        (await SingleWebhookAsync()).Outcome.Should().Be(WebhookOutcome.Applied);
    }

    [Fact]
    public async Task A_provider_outage_is_retried_on_the_backoff_then_given_up_and_marked_down()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        var (_, _, subscription) = await SeedAsync(PaymentProviders.Polar);
        _provider.Events["evt-1"] = Facts("sub_1");
        _provider.Subscriptions["sub_1"] = Report("sub_1", subscription.Id);
        for (var i = 0; i < 4; i++)
        {
            _provider.ReadFailures.Enqueue(SubscriptionError.ProviderUnavailable("Polar is down."));
        }

        await ReceiveAsync("evt-1");
        var health = _services.GetRequiredService<ProviderHealth>();
        var delays = new[] { 1, 5, 30 };
        foreach (var seconds in delays)
        {
            (await Processor().ProcessDueAsync(Ct)).Should().Be(1);
            var row = await SingleWebhookAsync();
            row.Outcome.Should().Be(WebhookOutcome.Pending);
            row.NextAttemptAt.Should().Be(_time.Now.AddSeconds(seconds));
            health.IsAvailable(PaymentProviders.Polar, _time.Now).Should().BeFalse();
            (await Processor().ProcessDueAsync(Ct)).Should().Be(0, "the retry is not due yet");

            _time.Now = _time.Now.AddMinutes(1);
        }

        (await Processor().ProcessDueAsync(Ct)).Should().Be(1);
        var failed = await SingleWebhookAsync();
        (failed.Outcome, failed.Attempts).Should().Be((WebhookOutcome.Failed, 4));
        failed.Error.Should().Contain("Polar is down.");
        _provider.Reads.Should().Be(4);
    }

    [Fact]
    public async Task Two_workers_never_both_claim_one_delivery_and_a_lapsed_claim_frees_it()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        await ReceiveAsync("evt-1");
        var id = (await SingleWebhookAsync()).Id;
        var inbox = Inbox();

        (await inbox.ClaimAsync(id, _time.Now, TimeSpan.FromMinutes(10), Ct)).Should().NotBeNull();
        (await inbox.ClaimAsync(id, _time.Now, TimeSpan.FromMinutes(10), Ct)).Should().BeNull();
        (await inbox.ListDueAsync(_time.Now, 10, Ct)).Should().BeEmpty();
        (await inbox.ClaimAsync(id, _time.Now.AddMinutes(11), TimeSpan.FromMinutes(10), Ct)).Should().NotBeNull();
    }

    [Fact]
    public async Task A_paid_order_gets_a_numbered_invoice_and_one_payment_however_often_it_arrives()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        var (_, _, subscription) = await SeedAsync(PaymentProviders.Polar);
        _provider.Subscriptions["sub_1"] = Report("sub_1", subscription.Id);
        _provider.Events["evt-sub"] = Facts("sub_1");
        await ReceiveAsync("evt-sub");
        await Processor().ProcessDueAsync(Ct);

        var renewed = Report("sub_1", subscription.Id) with { PeriodStart = End, PeriodEnd = End.AddMonths(1), ModifiedAt = End };
        _provider.Subscriptions["sub_1"] = renewed;
        var order = new ProviderOrder("ord_1", "sub_1", "cus_1", null, 900, "USD", End, End, End.AddMonths(1));
        _provider.Events["evt-order"] = new PaymentEventFacts(PaymentEventKind.OrderPaid, "sub_1", null) { Order = order };
        _provider.Events["evt-order-again"] = _provider.Events["evt-order"];
        await ReceiveAsync("evt-order");
        await ReceiveAsync("evt-order-again");
        _time.Now = End.AddMinutes(5);

        (await Processor().ProcessDueAsync(Ct)).Should().Be(2);

        await using var context = _database.CreateDbContext();
        var invoice = await context.Set<Invoice>().SingleAsync(Ct);
        (invoice.Number, invoice.Status, invoice.Total).Should().Be(("INV-000001", InvoiceStatus.Paid, 9m));
        (await context.Set<Payment>().SingleAsync(Ct)).Reference.Should().Be("ord_1");
        (await context.Set<Subscription>().SingleAsync(Ct)).PeriodEnd.Should().Be(End.AddMonths(1));
        (await context.Set<InvoiceSequence>().SingleAsync(Ct)).Next.Should().Be(2);
        (await context.Set<PaymentWebhookEvent>().CountAsync(e => e.Outcome == WebhookOutcome.Applied, Ct)).Should().Be(3);
    }

    [Fact]
    public async Task A_lost_dispute_marks_the_payment_and_locks_under_the_lock_policy()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        var (plan, _, _) = await SeedAsync(PaymentProviders.Manual);
        await using (var context = _database.CreateDbContext())
        {
            var stored = await context.Set<Subscription>().SingleAsync(Ct);
            stored.BindProvider(PaymentProviders.Polar, "cus_1", "sub_1").Should().BeNull();
            stored.Activate(Start, End).Should().BeNull();
            var invoice = ProviderPayments.InvoiceOrder(Order(), stored, plan).Value!;
            invoice.AssignNumber("INV-000001").Should().BeNull();
            context.Add(invoice);
            context.Add(ProviderPayments.RecordOrder(Order(), invoice, PaymentProviders.Polar, "card").Value!);
            await context.SaveChangesAsync(Ct);
        }

        _provider.Events["evt-open"] = Dispute(DisputeOutcome.Open);
        _provider.Events["evt-lost"] = Dispute(DisputeOutcome.Lost);
        await ReceiveAsync("evt-open");
        await ReceiveAsync("evt-lost");
        (await Processor().ProcessDueAsync(Ct)).Should().Be(2);

        await using var check = _database.CreateDbContext();
        (await check.Set<Payment>().SingleAsync(Ct)).Status.Should().Be(PaymentStatus.DisputeLost);
        (await check.Set<Subscription>().SingleAsync(Ct)).State.Should().Be(SubscriptionState.Locked);
    }

    [Fact]
    public async Task Kinds_without_a_consumer_fail_visibly_and_a_consumer_takes_its_kind()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        _provider.Events["evt-refund"] = new PaymentEventFacts(PaymentEventKind.Refund, null, null)
        {
            Refund = new ProviderRefundReport("re_1", "ord_1", null, 100, "USD", RefundStatus.Succeeded, Start),
        };
        _provider.Events["evt-oneoff"] = new PaymentEventFacts(PaymentEventKind.OneOffOrderPaid, null, "org-1");
        await ReceiveAsync("evt-refund");
        await ReceiveAsync("evt-oneoff");
        await ReceiveAsync("evt-unknown");

        (await Processor().ProcessDueAsync(Ct)).Should().Be(3);

        _refunds.Count.Should().Be(1);
        await using var context = _database.CreateDbContext();
        var rows = await context.Set<PaymentWebhookEvent>().ToListAsync(Ct);
        rows.Single(r => r.ProviderEventId == "evt-refund").Outcome.Should().Be(WebhookOutcome.Applied);
        rows.Single(r => r.ProviderEventId == "evt-unknown").Outcome.Should().Be(WebhookOutcome.Ignored);
        var oneOff = rows.Single(r => r.ProviderEventId == "evt-oneoff");
        (oneOff.Outcome, oneOff.Attempts).Should().Be((WebhookOutcome.Failed, 1));
        oneOff.Error.Should().Contain("OneOffOrderPaid");
    }

    [Fact]
    public async Task The_sweep_renews_manual_subscriptions_with_a_numbered_invoice_and_sends_reminders()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        var (_, _, manual) = await SeedAsync(PaymentProviders.Manual, activate: true);
        var (_, _, trialing) = await SeedAsync(PaymentProviders.Manual, trial: true);
        _time.Now = End.AddMinutes(1);

        var report = await Sweep().RunAsync(Ct);

        report.Claimed.Should().Be(2);
        await using var context = _database.CreateDbContext();
        var invoice = await context.Set<Invoice>().SingleAsync(Ct);
        (invoice.SubscriptionId, invoice.Number, invoice.Status, invoice.PeriodStart).Should().Be((manual.Id, "INV-000001", InvoiceStatus.Open, End));
        var renewed = await context.Set<Subscription>().SingleAsync(s => s.Id == manual.Id, Ct);
        renewed.PeriodEnd.Should().Be(End.AddMonths(1));
        renewed.RenewalAt.Should().BeAfter(_time.Now);
        var ended = await context.Set<Subscription>().SingleAsync(s => s.Id == trialing.Id, Ct);
        ended.State.Should().Be(SubscriptionState.Grace);
        (await Sweep().RunAsync(Ct)).Claimed.Should().Be(0, "every next review is in the future");

        _time.Now = ended.GraceEndsAt!.Value.AddDays(-1).AddMinutes(1);
        await Sweep().RunAsync(Ct);
        _notifier.Sent.Should().ContainSingle().Which.Should().Be((trialing.Id, SubscriptionAction.GraceEnding));
    }

    [Fact]
    public async Task A_provider_billed_renewal_is_looked_at_hourly_until_its_order_arrives()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        var (_, _, subscription) = await SeedAsync(PaymentProviders.Polar, activate: true);
        _time.Now = End.AddMinutes(1);

        (await Sweep().RunAsync(Ct)).Acted.Should().Be(1);

        await using var context = _database.CreateDbContext();
        var stored = await context.Set<Subscription>().SingleAsync(s => s.Id == subscription.Id, Ct);
        (stored.State, stored.RenewalAt).Should().Be((SubscriptionState.Active, _time.Now.AddHours(1)));
        (await context.Set<Invoice>().CountAsync(Ct)).Should().Be(0);
    }

    [Fact]
    public async Task Reconciliation_restores_access_but_leaves_a_loss_of_access_for_an_operator()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        var (_, _, behind) = await SeedAsync(PaymentProviders.Polar, activate: true, bind: "sub_behind");
        var (_, _, ended) = await SeedAsync(PaymentProviders.Polar, activate: true, bind: "sub_ended");
        _provider.Subscriptions["sub_behind"] = Report("sub_behind", behind.Id) with { PeriodStart = End, PeriodEnd = End.AddMonths(1), ModifiedAt = End };
        _provider.Subscriptions["sub_ended"] = Report("sub_ended", ended.Id) with { Status = ProviderStatus.Canceled, Ended = true, ModifiedAt = End };
        await ReceiveAsync("evt-lost-on-the-way");
        _time.Now = End.AddHours(1);

        var report = await _services.CreateScope().ServiceProvider.GetRequiredService<IProviderReconcileRunner>().RunAsync(Ct);

        report.Should().Be(new ReconcileReport(Requeued: 1, Checked: 2, Changed: 1, Drift: 1, Skipped: 0, Failed: 0));
        await using var context = _database.CreateDbContext();
        (await context.Set<Subscription>().SingleAsync(s => s.Id == behind.Id, Ct)).PeriodEnd.Should().Be(End.AddMonths(1));
        (await context.Set<Subscription>().SingleAsync(s => s.Id == ended.Id, Ct)).State.Should().Be(SubscriptionState.Active);
    }

    [Fact]
    public async Task Reconciliation_skips_a_provider_that_is_down()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        await SeedAsync(PaymentProviders.Polar, activate: true, bind: "sub_1");
        await SeedAsync(PaymentProviders.Polar, activate: true, bind: "sub_2");
        _provider.ReadFailures.Enqueue(SubscriptionError.ProviderUnavailable("Down.") with { RetryAt = _time.Now.AddMinutes(5) });

        var report = await _services.CreateScope().ServiceProvider.GetRequiredService<IProviderReconcileRunner>().RunAsync(Ct);

        (report.Skipped, report.Checked, _provider.Reads).Should().Be((2, 0, 1));
    }

    [Fact]
    public async Task A_plan_and_seat_change_made_at_the_provider_is_followed_on_an_event_and_left_as_drift_by_reconciliation()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        var (_, _, moved) = await SeedAsync(PaymentProviders.Polar, activate: true, bind: "sub_1");
        var (_, price, left) = await SeedAsync(PaymentProviders.Polar, activate: true, bind: "sub_2");
        var team = new Plan("Team");
        var teamPrice = Price.CreatePerUnit(team.Id, "USD", BillingInterval.Monthly, 0m, new PriceUnitTerms(5m, 0, null, null, null, [])).Value!;
        teamPrice.SetProviderPriceIds(new Dictionary<string, string> { [PaymentProviders.Polar] = "prod_team" }).Should().BeNull();
        await using (var seed = _database.CreateDbContext())
        {
            seed.AddRange(team, teamPrice);
            await seed.SaveChangesAsync(Ct);
        }

        _provider.Events["evt-1"] = Facts("sub_1");
        _provider.Subscriptions["sub_1"] = Report("sub_1", moved.Id) with { ProductId = "prod_team", Quantity = 4, ModifiedAt = Start.AddMinutes(5) };
        _provider.Subscriptions["sub_2"] = Report("sub_2", left.Id) with { ProductId = "prod_team", Quantity = 4, ModifiedAt = Start.AddMinutes(5) };
        await ReceiveAsync("evt-1");
        (await Processor().ProcessDueAsync(Ct)).Should().Be(1);
        var report = await _services.CreateScope().ServiceProvider.GetRequiredService<IProviderReconcileRunner>().ReconcileAsync(left.Id, Ct);

        report.Should().Be(ProviderSyncOutcome.Drift);
        await using var context = _database.CreateDbContext();
        var followed = await context.Set<Subscription>().SingleAsync(s => s.Id == moved.Id, Ct);
        (followed.PlanId, followed.PriceId, followed.Quantity).Should().Be((team.Id, teamPrice.Id, (int?)4));
        (await context.Set<Subscription>().SingleAsync(s => s.Id == left.Id, Ct)).PriceId.Should().Be(price.Id);
    }

    [Fact]
    public async Task Seats_scheduled_at_the_provider_for_the_renewal_are_scheduled_on_an_event()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        var (_, _, subscription) = await SeedAsync(PaymentProviders.Polar, activate: true, bind: "sub_1");
        var team = new Plan("Team");
        var teamPrice = Price.CreatePerUnit(team.Id, "USD", BillingInterval.Monthly, 0m, new PriceUnitTerms(5m, 0, null, null, null, [])).Value!;
        teamPrice.SetProviderPriceIds(new Dictionary<string, string> { [PaymentProviders.Polar] = "prod_team" }).Should().BeNull();
        await using (var seed = _database.CreateDbContext())
        {
            seed.AddRange(team, teamPrice);
            await seed.SaveChangesAsync(Ct);
        }

        _provider.Events["evt-1"] = Facts("sub_1");
        _provider.Subscriptions["sub_1"] = Report("sub_1", subscription.Id) with
        {
            ProductId = "prod_team",
            Quantity = 5,
            PendingChange = new ProviderPendingChange(null, 4, false, End),
            ModifiedAt = Start.AddMinutes(5),
        };
        await ReceiveAsync("evt-1");
        (await Processor().ProcessDueAsync(Ct)).Should().Be(1);

        await using var context = _database.CreateDbContext();
        var followed = await context.Set<Subscription>().SingleAsync(s => s.Id == subscription.Id, Ct);
        (followed.PriceId, followed.Quantity, followed.PendingQuantity).Should().Be((teamPrice.Id, (int?)5, (int?)4));
    }

    [Fact]
    public async Task An_applied_event_is_confirmed_with_the_provider_and_retried_until_it_is()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        var (_, _, subscription) = await SeedAsync(PaymentProviders.Polar);
        _provider.Events["evt-1"] = Facts("sub_1");
        _provider.Subscriptions["sub_1"] = Report("sub_1", subscription.Id);
        _provider.ConfirmFailures.Enqueue(SubscriptionError.ProviderUnavailable("Down."));
        await ReceiveAsync("evt-1");

        (await Processor().ProcessDueAsync(Ct)).Should().Be(1);
        (await SingleWebhookAsync()).Outcome.Should().Be(WebhookOutcome.Pending, "the changes are saved but the provider has not heard");
        _provider.Confirmed.Should().BeEmpty();
        _time.Now = _time.Now.AddMinutes(1);
        (await Processor().ProcessDueAsync(Ct)).Should().Be(1);

        (await SingleWebhookAsync()).Outcome.Should().Be(WebhookOutcome.Applied);
        _provider.Confirmed.Should().ContainSingle().Which.ProviderSubscriptionId.Should().Be("sub_1");
        await using var context = _database.CreateDbContext();
        (await context.Set<Subscription>().SingleAsync(Ct)).ProviderSubscriptionId.Should().Be("sub_1");
    }

    [Fact]
    public async Task A_subscription_bound_under_0_2_is_found_by_a_webhook_before_its_key_is_rewritten_and_the_save_rewrites_it()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        var (_, _, subscription) = await SeedAsync(PaymentProviders.Polar, activate: true, bind: "sub_1");
        await using (var legacy = _database.CreateDbContext())
        {
            // The key as 0.2 saved it: the plain pair, not the hash.
            await legacy.Set<Subscription>()
                .ExecuteUpdateAsync(u => u.SetProperty(s => EF.Property<string?>(s, SubscriptionModelBuilderExtensions.ProviderKeyProperty), "Polar:sub_1"), Ct);
            (await legacy.Set<Subscription>().WhereBoundTo(PaymentProviders.Polar, "sub_1").AnyAsync(Ct)).Should().BeFalse();
        }

        _provider.Events["evt-1"] = Facts("sub_1");
        _provider.Subscriptions["sub_1"] = Report("sub_1", subscription.Id) with { ModifiedAt = Start.AddMinutes(5) };
        await ReceiveAsync("evt-1");
        (await Processor().ProcessDueAsync(Ct)).Should().Be(1);

        (await SingleWebhookAsync()).Outcome.Should().Be(WebhookOutcome.Applied);
        await using var context = _database.CreateDbContext();
        var found = await context.Set<Subscription>().WhereBoundTo(PaymentProviders.Polar, "sub_1").SingleAsync(Ct);
        found.Id.Should().Be(subscription.Id, "applying the event saved the subscription, which rewrote its key");
        found.ProviderModifiedAt.Should().Be(Start.AddMinutes(5));
    }

    [Fact]
    public async Task Reconciliation_finds_a_first_payment_whose_webhooks_were_all_lost_and_leaves_old_checkouts_alone()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        var (_, _, lost) = await SeedAsync(PaymentProviders.Polar);
        var (_, _, abandoned) = await SeedAsync(PaymentProviders.Polar);
        await using (var seed = _database.CreateDbContext())
        {
            await seed.Set<Subscription>().Where(s => s.Id == lost.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.CreatedAt, _time.Now.AddDays(-1)), Ct);
            await seed.Set<Subscription>().Where(s => s.Id == abandoned.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.CreatedAt, _time.Now.AddDays(-30)), Ct);
        }

        _provider.Listed[lost.SubscriberId] = [Report("sub_other", Guid.NewGuid()), Report("sub_1", lost.Id)];
        _provider.Listed[abandoned.SubscriberId] = [Report("sub_2", abandoned.Id)];
        _provider.Subscriptions["sub_1"] = Report("sub_1", lost.Id) with { ModifiedAt = Start.AddMinutes(5) };

        var report = await _services.CreateScope().ServiceProvider.GetRequiredService<IProviderReconcileRunner>().RunAsync(Ct);

        report.Recovered.Should().Be(1);
        await using var context = _database.CreateDbContext();
        var found = await context.Set<Subscription>().SingleAsync(s => s.Id == lost.Id, Ct);
        (found.ProviderSubscriptionId, found.State).Should().Be(("sub_1", SubscriptionState.Active));
        (await context.Set<Subscription>().SingleAsync(s => s.Id == abandoned.Id, Ct)).ProviderSubscriptionId.Should().BeNull("a checkout older than the window is taken as abandoned");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_subscription_on_an_unlinked_product_fails_unchanged_and_a_replay_applies_it_once_linked(bool order)
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        var (_, price, subscription) = await SeedAsync(PaymentProviders.Polar);
        _provider.Subscriptions["sub_1"] = Report("sub_1", subscription.Id) with { ProductId = "prod_1" };
        _provider.Events["evt-1"] = order
            ? new PaymentEventFacts(PaymentEventKind.OrderPaid, "sub_1", null) { Order = Order() with { LocalSubscriptionId = subscription.Id } }
            : Facts("sub_1");
        await ReceiveAsync("evt-1");

        (await Processor().ProcessDueAsync(Ct)).Should().Be(1);

        var failed = await SingleWebhookAsync();
        (failed.Outcome, failed.Attempts).Should().Be((WebhookOutcome.Failed, 1));
        failed.Error.Should().Contain("prod_1");
        await using (var context = _database.CreateDbContext())
        {
            var stored = await context.Set<Subscription>().SingleAsync(Ct);
            (stored.State, stored.ProviderSubscriptionId).Should().Be((SubscriptionState.Incomplete, null));
            (await context.Set<Payment>().CountAsync(Ct)).Should().Be(0);
        }

        await LinkAsync(price.Id, "prod_1");
        (await Processor().ReplayAsync(failed.Id, Ct)).Should().BeTrue();
        (await Processor().ProcessDueAsync(Ct)).Should().Be(1);

        (await SingleWebhookAsync()).Outcome.Should().Be(WebhookOutcome.Applied);
        await using var check = _database.CreateDbContext();
        (await check.Set<Subscription>().SingleAsync(Ct)).State.Should().Be(SubscriptionState.Active);
    }

    [Fact]
    public async Task An_active_subscription_keeps_renewing_on_an_unlinked_product()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        var (_, _, subscription) = await SeedAsync(PaymentProviders.Polar, activate: true, bind: "sub_1");
        _provider.Subscriptions["sub_1"] = Report("sub_1", subscription.Id) with { ProductId = "prod_1", PeriodStart = End, PeriodEnd = End.AddMonths(1) };
        _provider.Events["evt-1"] = Facts("sub_1");
        await ReceiveAsync("evt-1");

        (await Processor().ProcessDueAsync(Ct)).Should().Be(1);

        (await SingleWebhookAsync()).Outcome.Should().Be(WebhookOutcome.Applied);
        await using var context = _database.CreateDbContext();
        (await context.Set<Subscription>().SingleAsync(Ct)).PeriodEnd.Should().Be(End.AddMonths(1));
    }

    [Fact]
    public async Task Reconciliation_leaves_a_first_payment_on_an_unlinked_product_as_drift_until_it_is_linked()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        var (_, price, subscription) = await SeedAsync(PaymentProviders.Polar, bind: "sub_1");
        _provider.Subscriptions["sub_1"] = Report("sub_1", subscription.Id) with { ProductId = "prod_1" };
        var runner = _services.CreateScope().ServiceProvider.GetRequiredService<IProviderReconcileRunner>();

        (await runner.ReconcileAsync(subscription.Id, Ct)).Should().Be(ProviderSyncOutcome.Drift);
        await using (var context = _database.CreateDbContext())
        {
            (await context.Set<Subscription>().SingleAsync(Ct)).State.Should().Be(SubscriptionState.Incomplete);
        }

        await LinkAsync(price.Id, "prod_1");
        (await runner.ReconcileAsync(subscription.Id, Ct)).Should().Be(ProviderSyncOutcome.Changed);
        await using var check = _database.CreateDbContext();
        (await check.Set<Subscription>().SingleAsync(Ct)).State.Should().Be(SubscriptionState.Active);
    }

    [Fact]
    public async Task A_provider_that_completes_its_events_is_asked_first_and_retried_while_down()
    {
        Assert.SkipUnless(_database.Available, _database.SkipReason);
        var (_, _, subscription) = await SeedAsync(PaymentProviders.Polar);
        _provider.Events["evt-1"] = Facts("sub_unknown");
        _provider.Resolved["evt-1"] = Facts("sub_1");
        _provider.Subscriptions["sub_1"] = Report("sub_1", subscription.Id);
        _provider.ResolveFailures.Enqueue(SubscriptionError.ProviderUnavailable("Down."));
        await ReceiveAsync("evt-1");

        (await Processor().ProcessDueAsync(Ct)).Should().Be(1);
        (await SingleWebhookAsync()).Outcome.Should().Be(WebhookOutcome.Pending);
        _time.Now = _time.Now.AddMinutes(1);
        (await Processor().ProcessDueAsync(Ct)).Should().Be(1);

        (await SingleWebhookAsync()).Outcome.Should().Be(WebhookOutcome.Applied);
        await using var context = _database.CreateDbContext();
        (await context.Set<Subscription>().SingleAsync(Ct)).ProviderSubscriptionId.Should().Be("sub_1");
    }

    private async Task LinkAsync(Guid priceId, string productId)
    {
        await using var context = _database.CreateDbContext();
        var price = await context.Set<Price>().SingleAsync(p => p.Id == priceId, Ct);
        price.SetProviderPriceIds(new Dictionary<string, string> { [PaymentProviders.Polar] = productId }).Should().BeNull();
        await context.SaveChangesAsync(Ct);
    }

    private static PaymentEventFacts Facts(string providerSubscriptionId) =>
        new(PaymentEventKind.Subscription, providerSubscriptionId, null);

    private static PaymentEventFacts Dispute(DisputeOutcome outcome) =>
        new(PaymentEventKind.Dispute, "sub_1", null) { Dispute = new ProviderDisputeReport("dp_1", "ord_1", "sub_1", 900, "USD", outcome, Start.AddDays(3)) };

    private static ProviderOrder Order() => new("ord_1", "sub_1", "cus_1", null, 900, "USD", Start, Start, End);

    private static ProviderSubscriptionState Report(string id, Guid local) =>
        new(id, "cus_1", null, null, null, ProviderStatus.Active, false, false, Start, End, Start) { LocalSubscriptionId = local };

    private async Task<Result<WebhookReceipt>> ReceiveAsync(string body, string signature = FakeProvider.Secret) =>
        await _services.CreateScope().ServiceProvider.GetRequiredService<WebhookReceiver>()
            .ReceiveAsync(PaymentProviders.Polar, FakeProvider.Delivery(body, signature), Ct);

    private WebhookProcessor Processor() => _services.CreateScope().ServiceProvider.GetRequiredService<WebhookProcessor>();

    private IWebhookInbox Inbox() => _services.CreateScope().ServiceProvider.GetRequiredService<IWebhookInbox>();

    private ISubscriptionSweepRunner Sweep() => _services.CreateScope().ServiceProvider.GetRequiredService<ISubscriptionSweepRunner>();

    private async Task<PaymentWebhookEvent> SingleWebhookAsync()
    {
        await using var context = _database.CreateDbContext();
        return await context.Set<PaymentWebhookEvent>().AsNoTracking().SingleAsync(Ct);
    }

    private async Task<(Plan Plan, Price Price, Subscription Subscription)> SeedAsync(
        string provider, bool activate = false, bool trial = false, string? bind = null)
    {
        var plan = new Plan("Pro") { GraceDays = 5 };
        var price = Price.Create(plan.Id, "USD", BillingInterval.Monthly, 9m).Value!;
        var subscription = new Subscription($"org-{Guid.NewGuid():N}", plan.Id, price.Id, provider);
        if (bind is not null)
        {
            subscription.BindProvider(provider, "cus_1", bind).Should().BeNull();
        }

        if (activate)
        {
            subscription.Activate(Start, End).Should().BeNull();
        }

        if (trial)
        {
            subscription.StartTrial(Start, End).Should().BeNull();
        }

        subscription.ScheduleReview(activate || trial ? End : SubscriptionSchedule.Never);
        await using var context = _database.CreateDbContext();
        context.AddRange(plan, price, subscription);
        await context.SaveChangesAsync(Ct);
        return (plan, price, subscription);
    }
}
