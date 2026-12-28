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

/// <summary>Introductory prices with units, upgrades and repricing; units added mid-period; renewals that start when paid.</summary>
public sealed class IntroAndUnitBillingTests
{
    private static readonly DateTime Jan1 = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Jan16 = new(2027, 1, 16, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Feb1 = new(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Mar1 = new(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void An_introductory_price_replaces_the_base_amount_and_extra_units_bill_in_full()
    {
        var plan = new Plan("Team");
        var price = Price.CreatePerUnit(plan.Id, "PKR", BillingInterval.Monthly, 1_000m, new PriceUnitTerms(200m, 3, 1, null, null, [])).Value!;
        price.SetIntro(500m, 2, 12).Should().BeNull();
        var subscription = new Subscription("org-1", plan.Id, price.Id);
        subscription.ChangeQuantity(10).Should().BeNull();
        subscription.GrantIntro(price).Should().BeNull();

        var invoice = ManualBilling.InvoiceFirstPeriod(subscription, plan, price, Jan1, 7).Value!;

        invoice.Total.Should().Be(1_900m);
        invoice.Lines[0].DiscountAmount.Should().Be(500m);
        (invoice.Lines[0].IntroPeriod, invoice.Lines[0].IntroPeriods).Should().Be((1, 2));
    }

    [Fact]
    public void An_upgrade_bills_the_first_introductory_period_on_its_own_invoice()
    {
        var (basic, pro) = (new Plan("Basic"), new Plan("Pro"));
        var basicPrice = Price.Create(basic.Id, "PKR", BillingInterval.Monthly, 1_000m).Value!;
        var proPrice = Price.Create(pro.Id, "PKR", BillingInterval.Monthly, 3_000m).Value!;
        proPrice.SetIntro(1_500m, 2, 12).Should().BeNull();
        var subscription = new Subscription("org-1", basic.Id, basicPrice.Id);
        subscription.Activate(Jan1, Feb1).Should().BeNull();

        var upgrade = ManualBilling.InvoiceUpgrade(subscription, pro, basicPrice, proPrice, null, Jan1, new UpgradeInvoiceOptions(7) { CurrentPeriodUnpaid = true }).Value!;
        upgrade.Invoice.Total.Should().Be(1_500m);
        upgrade.Invoice.Lines[0].IntroPeriod.Should().Be(1);
        ManualBilling.CompleteUpgrade(subscription, upgrade.Invoice, proPrice, null, Jan1).Should().BeNull();
        subscription.IntroPeriodsUsed.Should().Be(1);

        ManualBilling.Renew(subscription, pro, proPrice, Feb1, 7).Value!.Total.Should().Be(1_500m);
        ManualBilling.Renew(subscription, pro, proPrice, Mar1, 7).Value!.Total.Should().Be(3_000m);
    }

    [Fact]
    public void An_upgrade_within_the_plan_already_held_takes_no_introductory_price()
    {
        var plan = new Plan("Team");
        var price = Price.CreatePerUnit(plan.Id, "PKR", BillingInterval.Monthly, 0m, new PriceUnitTerms(100m, 0, 1, null, null, [])).Value!;
        var yearly = Price.Create(plan.Id, "PKR", BillingInterval.Yearly, 20_000m).Value!;
        yearly.SetIntro(10_000m, 1, 12).Should().BeNull();
        var subscription = new Subscription("org-1", plan.Id, price.Id);
        subscription.Activate(Jan1, Feb1).Should().BeNull();

        var upgrade = ManualBilling.InvoiceUpgrade(subscription, plan, price, yearly, null, Jan1, new UpgradeInvoiceOptions(7) { CurrentPeriodUnpaid = true }).Value!;

        upgrade.Invoice.Total.Should().Be(20_000m);
    }

    [Fact]
    public void Introductory_periods_follow_a_repriced_successor_of_the_same_plan_interval_and_currency()
    {
        var plan = new Plan("Pro");
        var first = Price.Create(plan.Id, "PKR", BillingInterval.Monthly, 3_000m).Value!;
        first.SetIntro(1_500m, 3, 12).Should().BeNull();
        var subscription = new Subscription("org-1", plan.Id, first.Id);
        subscription.GrantIntro(first).Should().BeNull();
        var invoice = ManualBilling.InvoiceFirstPeriod(subscription, plan, first, Jan1, 7).Value!;
        ManualBilling.RecordPayment(subscription, invoice, invoice.Total, "bank", "r-1", Jan1).IsSuccess.Should().BeTrue();

        var successor = Price.Create(plan.Id, "PKR", BillingInterval.Monthly, 3_500m).Value!;
        subscription.ScheduleChange(successor.Id).Should().BeNull();
        ManualBilling.Renew(subscription, plan, successor, Feb1, 7).Value!.Total.Should().Be(1_500m);
        subscription.IntroPeriodsUsed.Should().Be(2);

        var yearly = Price.Create(plan.Id, "PKR", BillingInterval.Yearly, 30_000m).Value!;
        var dollars = Price.Create(plan.Id, "USD", BillingInterval.Monthly, 12m).Value!;
        subscription.IntroAppliesTo(yearly).Should().BeFalse();
        subscription.IntroAppliesTo(dollars).Should().BeFalse();
    }

    [Fact]
    public void Added_units_bill_the_difference_for_the_time_left_and_keep_the_cycle()
    {
        var (plan, price, subscription) = FiveSeats();

        var invoice = ManualBilling.InvoiceAddedUnits(subscription, plan, price, 8, Jan16, new AddedUnitsOptions(7)).Value!;

        invoice.Total.Should().Be(154.84m);
        (invoice.PeriodStart, invoice.PeriodEnd).Should().Be((Jan16, Feb1));
        invoice.Lines[0].Quantity.Should().Be(3);
        subscription.Quantity.Should().Be(5);

        ManualBilling.RecordAddedUnitsPayment(subscription, invoice, 8, invoice.Total, "bank", "r-2", Jan16).IsSuccess.Should().BeTrue();
        subscription.Quantity.Should().Be(8);
        (subscription.PeriodStart, subscription.PeriodEnd).Should().Be((Jan1, Feb1));
        invoice.Status.Should().Be(InvoiceStatus.Paid);
    }

    [Fact]
    public void Added_units_can_be_held_from_the_moment_the_invoice_is_issued()
    {
        var (plan, price, subscription) = FiveSeats();

        var invoice = ManualBilling.InvoiceAddedUnits(subscription, plan, price, 8, Jan16, new AddedUnitsOptions(7) { ApplyAtIssue = true }).Value!;

        subscription.Quantity.Should().Be(8);
        ManualBilling.RecordAddedUnitsPayment(subscription, invoice, 8, invoice.Total, "bank", "r-3", Jan16).IsSuccess.Should().BeTrue();
        subscription.Quantity.Should().Be(8);
    }

    [Fact]
    public void Added_units_are_more_units_within_the_period_on_the_subscriptions_own_price()
    {
        var (plan, price, subscription) = FiveSeats();
        var other = Price.CreatePerUnit(plan.Id, "PKR", BillingInterval.Monthly, 0m, new PriceUnitTerms(90m, 0, 1, null, null, [])).Value!;

        ManualBilling.InvoiceAddedUnits(subscription, plan, price, 5, Jan16, new AddedUnitsOptions(7)).Error!.Code.Should().Be(SubscriptionErrorCodes.Validation);
        ManualBilling.InvoiceAddedUnits(subscription, plan, other, 8, Jan16, new AddedUnitsOptions(7)).Error!.Code.Should().Be(SubscriptionErrorCodes.Validation);
        ManualBilling.InvoiceAddedUnits(subscription, plan, price, 8, Feb1, new AddedUnitsOptions(7)).Error!.Code.Should().Be(SubscriptionErrorCodes.Validation);
    }

    [Fact]
    public void A_credit_worked_out_by_the_caller_replaces_the_one_from_this_library_and_its_excess_is_kept()
    {
        var (basic, pro) = (new Plan("Basic"), new Plan("Pro"));
        var basicPrice = Price.Create(basic.Id, "PKR", BillingInterval.Monthly, 1_000m).Value!;
        var proPrice = Price.Create(pro.Id, "PKR", BillingInterval.Monthly, 3_000m).Value!;
        var subscription = new Subscription("org-1", basic.Id, basicPrice.Id);
        subscription.Activate(Jan1, Feb1).Should().BeNull();

        var upgrade = ManualBilling.InvoiceUpgrade(subscription, pro, basicPrice, proPrice, null, Jan16, new UpgradeInvoiceOptions(7) { UnusedTimeCredit = 1_200m }).Value!;
        upgrade.Invoice.Total.Should().Be(1_800m);
        upgrade.ExcessCredit.Should().Be(0m);

        var generous = ManualBilling.InvoiceUpgrade(subscription, pro, basicPrice, proPrice, null, Jan16, new UpgradeInvoiceOptions(7) { UnusedTimeCredit = 3_400m }).Value!;
        generous.Invoice.Total.Should().Be(0m);
        generous.ExcessCredit.Should().Be(400m);

        ManualBilling.InvoiceUpgrade(subscription, pro, basicPrice, proPrice, null, Jan16, new UpgradeInvoiceOptions(7) { UnusedTimeCredit = -1m })
            .Error!.Code.Should().Be(SubscriptionErrorCodes.Validation);
    }

    [Fact]
    public void A_renewal_that_starts_when_paid_goes_past_due_and_renews_on_payment()
    {
        var (plan, price, subscription) = Monthly();

        var invoice = ManualBilling.Renew(subscription, plan, price, Feb1, new RenewalOptions(7) { Mode = RenewalMode.WhenPaid, DueFrom = RenewalDueFrom.PeriodStart }).Value!;

        subscription.State.Should().Be(SubscriptionState.PastDue);
        subscription.PeriodEnd.Should().Be(Feb1);
        (invoice.PeriodStart, invoice.DueAt).Should().Be((Feb1, Feb1.AddDays(7)));
        SubscriptionSchedule.DueAt(SubscriptionAction.Overdue, subscription, invoice.DueAt, Application.Billing.Models.BillingDials.Defaults)
            .Should().Be(invoice.DueAt.AddDays(7));

        ManualBilling.RecordPayment(subscription, invoice, invoice.Total, "bank", "r-4", Feb1.AddDays(3)).IsSuccess.Should().BeTrue();
        subscription.State.Should().Be(SubscriptionState.Active);
        (subscription.PeriodStart, subscription.PeriodEnd).Should().Be((Feb1, Mar1));
    }

    [Fact]
    public void A_renewal_that_starts_when_paid_but_costs_nothing_starts_at_once()
    {
        var (plan, price, subscription) = Monthly();

        var invoice = ManualBilling.Renew(subscription, plan, price, Feb1, new RenewalOptions(7) { Mode = RenewalMode.WhenPaid, CreditBalance = 5_000m }).Value!;

        invoice.Total.Should().Be(0m);
        subscription.State.Should().Be(SubscriptionState.Active);
        subscription.PeriodEnd.Should().Be(Mar1);
    }

    [Fact]
    public void A_renewal_that_starts_when_paid_is_issued_at_the_periods_end()
    {
        var (plan, price, subscription) = Monthly();

        ManualBilling.Renew(subscription, plan, price, Jan16, new RenewalOptions(7) { Mode = RenewalMode.WhenPaid })
            .Error!.Code.Should().Be(SubscriptionErrorCodes.Validation);
        subscription.State.Should().Be(SubscriptionState.Active);
    }

    [Fact]
    public void A_renewal_at_once_can_count_its_due_days_from_the_periods_start()
    {
        var (plan, price, subscription) = Monthly();

        var invoice = ManualBilling.Renew(subscription, plan, price, Jan16, new RenewalOptions(7) { DueFrom = RenewalDueFrom.PeriodStart }).Value!;

        invoice.DueAt.Should().Be(Feb1.AddDays(7));
        subscription.PeriodEnd.Should().Be(Mar1);
    }

    [Fact]
    public void A_provider_order_that_a_discount_covered_in_full_is_recorded_as_a_payment_of_zero()
    {
        var (plan, price, subscription) = Monthly();
        var invoice = ManualBilling.Renew(subscription, plan, price, Feb1, 7).Value!;
        var order = new ProviderOrder("order-0", "sub_1", "cus_1", "org-1", 0, "PKR", Feb1, Feb1, Mar1)
        {
            DiscountAmountMinor = 250_000,
        };

        var payment = ProviderPayments.RecordOrder(order, invoice, PaymentProviders.Polar, "card").Value!;

        (payment.Amount, payment.NormalizedReference).Should().Be((0m, "ORDER-0"));
        invoice.Status.Should().Be(InvoiceStatus.Paid);
        Payment.Record(invoice, PaymentProviders.Manual, "cash", 0m, "r-5", Feb1).IsSuccess.Should().BeFalse();
        Payment.Record(invoice, PaymentProviders.Polar, "card", -1m, "r-6", Feb1).IsSuccess.Should().BeFalse();
    }

    private static (Plan Plan, Price Price, Subscription Subscription) FiveSeats()
    {
        var plan = new Plan("Team");
        var price = Price.CreatePerUnit(plan.Id, "PKR", BillingInterval.Monthly, 0m, new PriceUnitTerms(100m, 0, 1, null, null, [])).Value!;
        var subscription = new Subscription("org-1", plan.Id, price.Id);
        subscription.ChangeQuantity(5).Should().BeNull();
        subscription.Activate(Jan1, Feb1).Should().BeNull();
        return (plan, price, subscription);
    }

    private static (Plan Plan, Price Price, Subscription Subscription) Monthly()
    {
        var plan = new Plan("Pro");
        var price = Price.Create(plan.Id, "PKR", BillingInterval.Monthly, 2_500m).Value!;
        var subscription = new Subscription("org-1", plan.Id, price.Id);
        subscription.Activate(Jan1, Feb1).Should().BeNull();
        return (plan, price, subscription);
    }
}
