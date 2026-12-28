using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Invoices.Services;
using MasonLab.Subscriptions.Application.Lifecycle.Services;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Tests;

public sealed class SqliteStoreTests() : StoreTests(new SqliteDatabase());

public sealed class PostgresStoreTests() : StoreTests(new PostgresDatabase());

public sealed class SqlServerStoreTests() : StoreTests(new SqlServerDatabase());

#if MYSQL
public sealed class MySqlStoreTests() : StoreTests(new MySqlDatabase());
#endif

#if ORACLE
public sealed class OracleStoreTests() : StoreTests(new OracleDatabase());
#endif

/// <summary>The mapping round-trips every type, and the concurrency, claim and inbox calls hold under contention.</summary>
public abstract class StoreTests(TestDatabase database) : IAsyncDisposable
{
    private static readonly DateTime Jan31 = new(2027, 1, 31, 9, 0, 0, DateTimeKind.Utc);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return database.DisposeAsync();
    }

    [Fact]
    public async Task Every_type_round_trips_with_its_private_state()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var plan = new Plan("Pro") { TrialDays = 14, GraceDays = 7, MoneyBackDays = 30 };
        var price = Price.CreatePerUnit(
            plan.Id, "USD", BillingInterval.Monthly, 10m,
            new PriceUnitTerms(null, 5, 1, 100, PriceBandMode.Graduated, [new PriceBand(6, 8m), new PriceBand(11, 6m)])).Value!;
        price.SetIntro(5m, 3, maxMonths: 12).Should().BeNull();
        price.SetProviderPriceIds(new Dictionary<string, string> { ["Polar"] = "prod_123" }).Should().BeNull();
        var subscription = new Subscription("org-42", plan.Id, price.Id, PaymentProviders.Manual);
        subscription.ChangeQuantity(12).Should().BeNull();
        subscription.GrantIntro(price).Should().BeNull();
        var invoice = ManualBilling.InvoiceFirstPeriod(subscription, plan, price, Jan31, 7).Value!;
        invoice.AssignNumber(InvoiceNumber.Format("INV-", 1)).Should().BeNull();
        var payment = ManualBilling.RecordPayment(subscription, invoice, invoice.Total, "bank transfer", "IBFT-1", Jan31.AddDays(1)).Value!;

        await using (var context = database.CreateDbContext())
        {
            context.AddRange(plan, price, subscription, invoice, payment);
            context.Add(PlanGrant.For(plan.Id, EntitlementGrant.Seats(5)));
            context.Add(new PlanFeatureLine { PlanId = plan.Id, Kind = PlanLineKind.Limit, Text = "Up to 5 seats", Tooltip = "Add more any time", EntitlementKey = "seats" });
            await context.SaveChangesAsync(Ct);
        }

        await using (var context = database.CreateDbContext())
        {
            var storedPlan = await context.Set<Plan>().SingleAsync(Ct);
            storedPlan.Id.Should().Be(plan.Id);
            storedPlan.CreatedBy.Should().Be(AuditInterceptor.Actor);
            storedPlan.CreatedAt.Should().BeAfter(DateTime.UnixEpoch);
            var storedPrice = await context.Set<Price>().SingleAsync(Ct);
            storedPrice.Bands.Should().Equal(price.Bands);
            storedPrice.ProviderPriceIds.Should().ContainKey("Polar").WhoseValue.Should().Be("prod_123");
            storedPrice.IntroAmount.Should().Be(5m);
            storedPrice.Quote(12).Amount.Should().Be(price.Quote(12).Amount);

            var stored = await context.Set<Subscription>().SingleAsync(Ct);
            stored.State.Should().Be(SubscriptionState.Active);
            stored.SubscriberId.Should().Be("org-42");
            stored.PlansHeld.Should().Equal(plan.Id);
            stored.Quantity.Should().Be(12);
            stored.IntroPeriodsUsed.Should().Be(1);
            (stored.IntroInterval, stored.IntroCurrency).Should().Be((BillingInterval.Monthly, "USD"));
            stored.PeriodEnd.Should().Be(subscription.PeriodEnd);
            stored.BillingAnchor.Should().Be(subscription.BillingAnchor);

            var storedInvoice = await context.Set<Invoice>().SingleAsync(Ct);
            storedInvoice.Number.Should().Be("INV-000001");
            storedInvoice.Status.Should().Be(InvoiceStatus.Paid);
            storedInvoice.Lines.Should().BeEquivalentTo(invoice.Lines);
            (await context.Set<Payment>().SingleAsync(Ct)).NormalizedReference.Should().Be("IBFT-1");
            (await context.Set<Plan>().SingleAsync(Ct)).MoneyBackDays.Should().Be(30);
            (await context.Set<PlanGrant>().SingleAsync(Ct)).ToGrant().Should().Be(EntitlementGrant.Seats(5));
            var line = await context.Set<PlanFeatureLine>().SingleAsync(Ct);
            (line.Kind, line.Text, line.Tooltip, line.EntitlementKey).Should().Be((PlanLineKind.Limit, "Up to 5 seats", "Add more any time", "seats"));
        }
    }

    [Fact]
    public async Task Two_writers_of_one_subscription_cannot_both_save()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var (_, _, subscription) = await SeedAsync();

        await using var first = database.CreateDbContext();
        await using var second = database.CreateDbContext();
        var mine = await first.Set<Subscription>().SingleAsync(s => s.Id == subscription.Id, Ct);
        var theirs = await second.Set<Subscription>().SingleAsync(s => s.Id == subscription.Id, Ct);

        mine.Activate(Jan31, Jan31.AddMonths(1)).Should().BeNull();
        await first.SaveChangesAsync(Ct);
        theirs.StartTrial(Jan31, Jan31.AddDays(14)).Should().BeNull();

        await FluentActions.Awaiting(() => second.SaveChangesAsync(Ct)).Should().ThrowAsync<DbUpdateConcurrencyException>();
    }

    [Fact]
    public async Task Two_payments_of_one_open_invoice_cannot_both_save()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var (plan, price, subscription) = await SeedAsync();
        var invoice = ManualBilling.InvoiceFirstPeriod(subscription, plan, price, Jan31, 7).Value!;
        await using (var context = database.CreateDbContext())
        {
            context.Add(invoice);
            await context.SaveChangesAsync(Ct);
        }

        await using var first = database.CreateDbContext();
        await using var second = database.CreateDbContext();
        var mine = await first.Set<Invoice>().SingleAsync(i => i.Id == invoice.Id, Ct);
        var theirs = await second.Set<Invoice>().SingleAsync(i => i.Id == invoice.Id, Ct);
        first.Add(Payment.Record(mine, "Polar", "card", mine.Total, "order-1", Jan31).Value!);
        mine.MarkPaid(Jan31).Should().BeNull();
        await first.SaveChangesAsync(Ct);

        second.Add(Payment.Record(theirs, "Polar", "card", theirs.Total, "order-2", Jan31).Value!);
        theirs.MarkPaid(Jan31).Should().BeNull();
        await FluentActions.Awaiting(() => second.SaveChangesAsync(Ct)).Should().ThrowAsync<DbUpdateConcurrencyException>();

        await using var check = database.CreateDbContext();
        (await check.Set<Payment>().CountAsync(p => p.InvoiceId == invoice.Id, Ct)).Should().Be(1);
    }

    [Fact]
    public async Task Sweep_workers_never_claim_the_same_subscription_and_a_lapsed_claim_frees_it()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var (plan, price, _) = await SeedAsync(dueAt: Jan31);
        await using (var context = database.CreateDbContext())
        {
            for (var i = 0; i < 3; i++)
            {
                var due = new Subscription($"org-{i}", plan.Id, price.Id);
                due.ScheduleReview(Jan31.AddMinutes(i));
                context.Add(due);
            }

            var later = new Subscription("org-later", plan.Id, price.Id);
            later.ScheduleReview(Jan31.AddDays(1));
            context.Add(later);
            await context.SaveChangesAsync(Ct);
        }

        var now = Jan31.AddHours(1);
        await using var workerA = database.CreateDbContext();
        await using var workerB = database.CreateDbContext();

        var a = await workerA.ClaimDueAsync(now, TimeSpan.FromMinutes(5), 2, Ct);
        var b = await workerB.ClaimDueAsync(now, TimeSpan.FromMinutes(5), 10, Ct);

        a.Should().HaveCount(2);
        b.Should().HaveCount(2);
        a.Select(s => s.Id).Should().NotIntersectWith(b.Select(s => s.Id));
        (await workerB.ClaimDueAsync(now, TimeSpan.FromMinutes(5), 10, Ct)).Should().BeEmpty();

        // A worker finishes one: it sets the next review and releases the claim in the same save.
        var done = a[0];
        done.ScheduleReview(now.AddDays(30));
        workerA.ReleaseClaim(done);
        await workerA.SaveChangesAsync(Ct);

        await using var workerC = database.CreateDbContext();
        (await workerC.ClaimDueAsync(now.AddMinutes(10), TimeSpan.FromMinutes(5), 10, Ct))
            .Should().HaveCount(3, "the lapsed claims free the other three; the finished one is not due");
    }

    [Fact]
    public async Task Invoice_numbers_follow_the_sequence_and_two_savers_never_share_one()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var (plan, price, subscription) = await SeedAsync();
        Invoice NewInvoice() => ManualBilling.InvoiceFirstPeriod(subscription, plan, price, Jan31, 7).Value!;

        await using (var context = database.CreateDbContext())
        {
            var first = NewInvoice();
            (await context.AssignInvoiceNumberAsync(first, cancellationToken: Ct)).Should().BeNull();
            context.Add(first);
            await context.SaveChangesAsync(Ct);
            first.Number.Should().Be("INV-000001");
            (await context.AssignInvoiceNumberAsync(NewInvoice(), "not valid!", Ct))!.Code.Should().Be(SubscriptionErrorCodes.Validation);
        }

        await using var writerA = database.CreateDbContext();
        await using var writerB = database.CreateDbContext();
        var mine = NewInvoice();
        var theirs = NewInvoice();
        (await writerA.AssignInvoiceNumberAsync(mine, cancellationToken: Ct)).Should().BeNull();
        (await writerB.AssignInvoiceNumberAsync(theirs, cancellationToken: Ct)).Should().BeNull();
        (mine.Number, theirs.Number).Should().Be(("INV-000002", "INV-000002"));
        writerA.Add(mine);
        writerB.Add(theirs);
        await writerA.SaveChangesAsync(Ct);

        await FluentActions.Awaiting(() => writerB.SaveChangesAsync(Ct)).Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task A_redelivered_webhook_is_recognised()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var envelope = new PaymentWebhookEnvelope("evt_1", "subscription.updated", """{"id":"sub_1"}""");

        var stored = await database.ReceiveAsync("Polar", envelope, Jan31, Ct);
        stored.Should().NotBeNull();
        stored!.ToEnvelope().Should().Be(envelope);

        (await database.ReceiveAsync("Polar", envelope, Jan31, Ct)).Should().BeNull();
        (await database.ReceiveAsync("Manual", envelope, Jan31, Ct)).Should().NotBeNull("event ids are unique per provider");
    }

    [Fact]
    public async Task A_provider_subscription_binds_one_subscription_and_unbound_ones_never_clash()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var (plan, price, _) = await SeedAsync();
        await using var context = database.CreateDbContext();
        var first = new Subscription("org-1", plan.Id, price.Id);
        var second = new Subscription("org-2", plan.Id, price.Id);
        context.AddRange(first, second, new Subscription("org-3", plan.Id, price.Id));
        first.BindProvider(PaymentProviders.Polar, "cus_1", "sub_1").Should().BeNull();
        second.BindProvider(PaymentProviders.Polar, "cus_2", "sub_2").Should().BeNull();
        await context.SaveChangesAsync(Ct);

        var clash = new Subscription("org-4", plan.Id, price.Id);
        clash.BindProvider(PaymentProviders.Polar, "cus_4", "sub_1").Should().BeNull();
        context.Add(clash);

        await FluentActions.Awaiting(() => context.SaveChangesAsync(Ct)).Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task A_store_purchase_token_of_a_thousand_characters_binds_once_and_is_found_by_its_key()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var (plan, price, _) = await SeedAsync();
        var token = new string('t', Subscription.MaxProviderIdLength - 24) + "-0123456789abcdefghijk";
        await using (var context = database.CreateDbContext())
        {
            var bound = new Subscription("org-1", plan.Id, price.Id);
            bound.BindProvider("GooglePlay", new string('c', Subscription.MaxProviderIdLength), token).Should().BeNull();
            context.Add(bound);
            await context.SaveChangesAsync(Ct);
        }

        await using (var context = database.CreateDbContext())
        {
            var found = await context.Set<Subscription>().WhereBoundTo("GooglePlay", token).SingleAsync(Ct);
            found.ProviderSubscriptionId.Should().Be(token);
            (await context.Set<Subscription>().WhereBoundTo("GooglePlay", token[..^1] + "x").AnyAsync(Ct)).Should().BeFalse();

            var clash = new Subscription("org-2", plan.Id, price.Id);
            clash.BindProvider("GooglePlay", "acct-2", token).Should().BeNull();
            context.Add(clash);
            await FluentActions.Awaiting(() => context.SaveChangesAsync(Ct)).Should().ThrowAsync<DbUpdateException>();
        }
    }

    [Fact]
    public async Task Keys_saved_before_they_were_hashed_are_still_found_and_rewritten_once()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var (plan, price, _) = await SeedAsync();
        await using (var context = database.CreateDbContext())
        {
            for (var i = 0; i < 3; i++)
            {
                var subscription = new Subscription($"org-{i}", plan.Id, price.Id);
                subscription.BindProvider(PaymentProviders.Polar, $"cus_{i}", $"sub_{i}").Should().BeNull();
                context.Add(subscription);
            }

            await context.SaveChangesAsync(Ct);
            await context.Set<Subscription>()
                .Where(s => s.ProviderSubscriptionId != null)
                .ExecuteUpdateAsync(u => u.SetProperty(s => EF.Property<string?>(s, SubscriptionModelBuilderExtensions.ProviderKeyProperty), s => "Polar:" + s.ProviderSubscriptionId), Ct);
        }

        await using (var context = database.CreateDbContext())
        {
            (await context.Set<Subscription>().WhereBoundTo(PaymentProviders.Polar, "sub_1").AnyAsync(Ct)).Should().BeFalse();
            var old = await context.Set<Subscription>().FindBoundToAsync(PaymentProviders.Polar, "sub_1", Ct);
            old!.SubscriberId.Should().Be("org-1", "a row the refresh has not reached is still found by its full id");
            old.ChangeQuantity(2).Should().BeNull();
            await context.SaveChangesAsync(Ct);
            (await context.Set<Subscription>().WhereBoundTo(PaymentProviders.Polar, "sub_1").AnyAsync(Ct)).Should().BeTrue("saving rewrote its key");
        }

        await using (var context = database.CreateDbContext())
        {
            (await context.RefreshProviderKeysAsync(batchSize: 2, Ct)).Should().Be(2);
            (await context.RefreshProviderKeysAsync(batchSize: 2, Ct)).Should().Be(0);
            (await context.Set<Subscription>().WhereBoundTo(PaymentProviders.Polar, "sub_2").SingleAsync(Ct)).SubscriberId.Should().Be("org-2");
        }
    }

    [Fact]
    public async Task One_receipt_is_recorded_once_however_it_was_typed()
    {
        Assert.SkipUnless(database.Available, database.SkipReason);
        var (plan, price, subscription) = await SeedAsync();
        var invoice = Invoice.Issue("org-42", subscription.Id, "USD", [new InvoiceLine(InvoiceLineKind.Charge, "Pro", 1, 9m, 9m)], Jan31, Jan31, Jan31, Jan31.AddMonths(1)).Value!;
        await using var context = database.CreateDbContext();
        context.Add(invoice);
        context.Add(Payment.Record(invoice, "Manual", "cash", 9m, "rcpt-7", Jan31).Value!);
        await context.SaveChangesAsync(Ct);

        context.Add(Payment.Record(invoice, "Manual", "cash", 9m, " RCPT-7 ", Jan31).Value!);

        await FluentActions.Awaiting(() => context.SaveChangesAsync(Ct)).Should().ThrowAsync<DbUpdateException>();
        plan.Should().NotBeNull();
        price.Should().NotBeNull();
    }

    private async Task<(Plan Plan, Price Price, Subscription Subscription)> SeedAsync(DateTime? dueAt = null)
    {
        var plan = new Plan("Pro");
        var price = Price.Create(plan.Id, "USD", BillingInterval.Monthly, 9m).Value!;
        var subscription = new Subscription("org-42", plan.Id, price.Id);
        subscription.ScheduleReview(dueAt ?? SubscriptionSchedule.Never);
        await using var context = database.CreateDbContext();
        context.AddRange(plan, price, subscription);
        await context.SaveChangesAsync(Ct);
        return (plan, price, subscription);
    }
}
