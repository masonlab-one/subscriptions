using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Invoices.Models;
using MasonLab.Subscriptions.Application.Invoices.Services;
using MasonLab.Subscriptions.Application.Lifecycle.Services;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Application.Providers.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Tests;

/// <summary>
/// A scheduled move's introductory price, the unused time of added units, extra renewal lines, an upgrade in grace and
/// the lines of a provider order.
/// </summary>
public sealed class RenewalTermsAndProviderLineTests
{
    private static readonly DateTime Jan1 = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Jan11 = new(2027, 1, 11, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Jan21 = new(2027, 1, 21, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Feb1 = new(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Mar1 = new(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Apr1 = new(2027, 4, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_scheduled_move_to_a_plan_never_held_bills_its_first_introductory_period_at_the_renewal()
    {
        var (basic, lite) = (new Plan("Basic"), new Plan("Lite"));
        var basicPrice = Price.Create(basic.Id, "USD", BillingInterval.Monthly, 30m).Value!;
        var litePrice = Price.Create(lite.Id, "USD", BillingInterval.Monthly, 20m).Value!;
        litePrice.SetIntro(5m, 2, 12).Should().BeNull();
        var subscription = new Subscription("org-1", basic.Id, basicPrice.Id);
        subscription.Activate(Jan1, Feb1).Should().BeNull();
        subscription.ScheduleChange(litePrice.Id).Should().BeNull();

        var quote = BillingCycle.QuoteRenewal(subscription, litePrice);
        (quote.Amount, quote.DiscountAmount, quote.IntroPeriod, quote.IntroPeriods).Should().Be((5m, 15m, 1, 2));

        var first = ManualBilling.Renew(subscription, lite, litePrice, Feb1, 7).Value!;
        first.Total.Should().Be(5m);
        (first.Lines[0].UnitAmount, first.Lines[0].DiscountAmount, first.Lines[0].IntroPeriod).Should().Be((20m, 15m, 1));
        (subscription.PlanId, subscription.IntroPeriodsUsed).Should().Be((lite.Id, 1));

        ManualBilling.Renew(subscription, lite, litePrice, Mar1, 7).Value!.Lines[0].IntroPeriod.Should().Be(2);
        ManualBilling.Renew(subscription, lite, litePrice, Apr1, 7).Value!.Total.Should().Be(20m);
    }

    [Fact]
    public void A_scheduled_move_back_to_a_plan_held_before_bills_in_full()
    {
        var (basic, lite) = (new Plan("Basic"), new Plan("Lite"));
        var basicPrice = Price.Create(basic.Id, "USD", BillingInterval.Monthly, 30m).Value!;
        basicPrice.SetIntro(10m, 2, 12).Should().BeNull();
        var litePrice = Price.Create(lite.Id, "USD", BillingInterval.Monthly, 20m).Value!;
        var subscription = new Subscription("org-1", lite.Id, litePrice.Id);
        subscription.Activate(Jan1, Feb1).Should().BeNull();
        subscription.ChangePlan(basic.Id, basicPrice);
        subscription.ChangePlan(lite.Id, litePrice);
        subscription.ScheduleChange(basicPrice.Id).Should().BeNull();

        ManualBilling.Renew(subscription, basic, basicPrice, Feb1, 7).Value!.Total.Should().Be(30m);
    }

    [Fact]
    public void With_what_the_period_was_paid_the_upgrade_credit_counts_paid_added_units_over_their_own_dates()
    {
        var (team, business) = (new Plan("Team"), new Plan("Business"));
        var teamPrice = Price.CreatePerUnit(team.Id, "USD", BillingInterval.Monthly, 0m, new PriceUnitTerms(10m, 0, 1, null, null, [])).Value!;
        var businessPrice = Price.CreatePerUnit(business.Id, "USD", BillingInterval.Monthly, 0m, new PriceUnitTerms(20m, 0, 1, null, null, [])).Value!;
        var subscription = new Subscription("org-1", team.Id, teamPrice.Id);
        subscription.ChangeQuantity(2).Should().BeNull();
        var period = ManualBilling.InvoiceFirstPeriod(subscription, team, teamPrice, Jan1, 7).Value!;
        ManualBilling.RecordPayment(subscription, period, period.Total, "bank", "r1", Jan1).IsSuccess.Should().BeTrue();
        var added = ManualBilling.InvoiceAddedUnits(subscription, team, teamPrice, 5, Jan11, new AddedUnitsOptions(7)).Value!;
        ManualBilling.RecordAddedUnitsPayment(subscription, added, 5, added.Total, "bank", "r2", Jan11).IsSuccess.Should().BeTrue();

        decimal Credit(UpgradeInvoiceOptions options) => -ManualBilling.InvoiceUpgrade(subscription, business, teamPrice, businessPrice, 5, Jan21, options)
            .Value!.Invoice.Lines.Single(line => line.Kind == InvoiceLineKind.UnusedTimeCredit).Amount;

        // 2 units paid for the whole period and 3 added on the 11th, 11 of 31 days left.
        Credit(new UpgradeInvoiceOptions(7)).Should().Be(17.74m);
        Credit(new UpgradeInvoiceOptions(7) { PaidForCurrentPeriod = 20m, AddedUnitsInvoices = [added] }).Should().Be(17.74m);
        Credit(new UpgradeInvoiceOptions(7) { PaidForCurrentPeriod = 20m }).Should().Be(7.10m);
    }

    [Fact]
    public void Extra_lines_count_in_the_total_that_decides_whether_a_renewal_waits_for_payment()
    {
        var plan = new Plan("Basic");
        var price = Price.Create(plan.Id, "USD", BillingInterval.Monthly, 20m).Value!;
        var subscription = new Subscription("org-1", plan.Id, price.Id);
        subscription.Activate(Jan1, Feb1).Should().BeNull();
        var coupon = new InvoiceLine(InvoiceLineKind.Discount, "Launch coupon", 1, -20m, -20m);

        var free = ManualBilling.Renew(subscription, plan, price, Feb1, new RenewalOptions(7) { Mode = RenewalMode.WhenPaid, ExtraLines = [coupon] }).Value!;
        free.Total.Should().Be(0m);
        (subscription.State, subscription.PeriodEnd).Should().Be((SubscriptionState.Active, Mar1));

        var addOn = new InvoiceLine(InvoiceLineKind.AddOn, "Extra storage", 1, 5m, 5m);
        var billed = ManualBilling.Renew(
            subscription, plan, price, Mar1, new RenewalOptions(7) { Mode = RenewalMode.WhenPaid, ExtraLines = [addOn], CreditBalance = 30m }).Value!;
        billed.Lines.Select(line => line.Kind).Should().Equal(InvoiceLineKind.Charge, InvoiceLineKind.AddOn, InvoiceLineKind.AccountCredit);
        (billed.Lines[2].Amount, billed.Total).Should().Be((-25m, 0m));
        subscription.State.Should().Be(SubscriptionState.Active);

        var credit = new InvoiceLine(InvoiceLineKind.AccountCredit, "Credit", 1, -5m, -5m);
        ManualBilling.Renew(subscription, plan, price, Apr1, new RenewalOptions(7) { ExtraLines = [credit] }).Error!.Code
            .Should().Be(SubscriptionErrorCodes.Validation);
    }

    [Fact]
    public void A_subscription_in_grace_upgrades_by_paying_the_new_plan_in_full()
    {
        var (basic, pro) = (new Plan("Basic"), new Plan("Pro"));
        var basicPrice = Price.Create(basic.Id, "USD", BillingInterval.Monthly, 10m).Value!;
        var proPrice = Price.Create(pro.Id, "USD", BillingInterval.Monthly, 30m).Value!;
        var subscription = new Subscription("org-1", basic.Id, basicPrice.Id);
        subscription.StartTrial(Jan1, Jan11).Should().BeNull();
        subscription.EnterGrace(Jan21).Should().BeNull();

        var upgrade = ManualBilling.InvoiceUpgrade(subscription, pro, basicPrice, proPrice, null, Jan11, new UpgradeInvoiceOptions(7)).Value!;
        upgrade.Invoice.Total.Should().Be(30m);
        upgrade.Invoice.Lines.Should().ContainSingle();

        ManualBilling.RecordUpgradePayment(subscription, upgrade.Invoice, proPrice, null, 30m, "bank", "r1", Jan11).IsSuccess.Should().BeTrue();
        (subscription.State, subscription.PlanId, subscription.PeriodEnd).Should().Be((SubscriptionState.Active, pro.Id, Feb1.AddDays(10)));
    }

    [Fact]
    public void A_provider_order_line_keeps_its_units_the_unit_amount_before_discount_and_the_introductory_period()
    {
        var team = new Plan("Team");
        var price = Price.CreatePerUnit(team.Id, "USD", BillingInterval.Monthly, 10m, new PriceUnitTerms(10m, 1, 1, null, null, [])).Value!;
        price.SetIntro(0m, 2, 12, new Dictionary<string, string> { [PaymentProviders.Polar] = "disc_intro" }).Should().BeNull();
        var subscription = new Subscription("org-1", team.Id, price.Id, PaymentProviders.Polar);
        subscription.ChangeQuantity(5).Should().BeNull();
        subscription.GrantIntro(price).Should().BeNull();
        var order = new ProviderOrder("ord-1", "sub_1", "cus_1", "org-1", 4_000, "USD", Jan1, Jan1, Feb1)
        {
            DiscountAmountMinor = 1_000,
            ProviderDiscountId = "disc_coupon",
            Quantity = 5,
        };

        var line = ProviderPayments.InvoiceOrder(order, subscription, team, price).Value!.Lines[0];
        (line.Quantity, line.UnitAmount, line.Amount, line.DiscountAmount, line.DiscountLabel)
            .Should().Be((5, 10m, 40m, 10m, ProviderPayments.DiscountLabel));
        line.IntroPeriod.Should().BeNull();

        var intro = ProviderPayments.InvoiceOrder(order with { ProviderDiscountId = "disc_intro" }, subscription, team, price).Value!.Lines[0];
        (intro.IntroPeriod, intro.IntroPeriods, intro.DiscountLabel).Should().Be((1, 2, InvoiceTexts.English.IntroductoryPrice));
        subscription.IntroPeriodsUsed.Should().Be(1);

        ProviderPayments.InvoiceOrder(order, subscription, team).Value!.Lines[0].Description.Should().Be("Team");
    }
}
