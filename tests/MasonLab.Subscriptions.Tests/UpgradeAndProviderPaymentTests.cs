using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Invoices.Services;
using MasonLab.Subscriptions.Application.Plans.Services;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Application.Providers.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Tests;

/// <summary>Mid-period upgrades billed by hand, provider orders and refunds, and the plans' display order.</summary>
public sealed class UpgradeAndProviderPaymentTests
{
    private static readonly DateTime Jan1 = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Feb1 = new(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly Plan _basic = new("Basic");
    private readonly Plan _pro = new("Pro") { MoneyBackDays = 14 };
    private readonly Price _basicMonthly;
    private readonly Price _proMonthly;
    private readonly Subscription _subscription;

    public UpgradeAndProviderPaymentTests()
    {
        _basicMonthly = Price.Create(_basic.Id, "PKR", BillingInterval.Monthly, 3_100m).Value!;
        _proMonthly = Price.Create(_pro.Id, "PKR", BillingInterval.Monthly, 6_200m).Value!;
        _subscription = new Subscription("org-7", _basic.Id, _basicMonthly.Id);
        _subscription.Activate(Jan1, Feb1).Should().BeNull();
    }

    [Fact]
    public void An_upgrade_mid_period_credits_the_unused_time_and_restarts_the_cycle_once_paid()
    {
        var halfway = Jan1.AddDays(15.5);

        var upgrade = ManualBilling.InvoiceUpgrade(_subscription, _pro, _basicMonthly, _proMonthly, null, halfway, dueDays: 3).Value!;

        var invoice = upgrade.Invoice;
        invoice.Lines.Select(l => l.Kind).Should().Equal(InvoiceLineKind.Charge, InvoiceLineKind.UnusedTimeCredit);
        invoice.Lines[1].Amount.Should().Be(-1_550m);
        invoice.Total.Should().Be(4_650m);
        invoice.PeriodStart.Should().Be(halfway);
        invoice.PeriodEnd.Should().Be(halfway.AddMonths(1));
        upgrade.ExcessCredit.Should().Be(0m);
        _subscription.PlanId.Should().Be(_basic.Id, "nothing changes before the invoice is paid");

        var payment = ManualBilling.RecordUpgradePayment(_subscription, invoice, _proMonthly, null, 4_650m, "bank transfer", "ibft-1", halfway).Value!;

        payment.Amount.Should().Be(4_650m);
        invoice.Status.Should().Be(InvoiceStatus.Paid);
        _subscription.PlanId.Should().Be(_pro.Id);
        _subscription.PriceId.Should().Be(_proMonthly.Id);
        _subscription.PeriodStart.Should().Be(halfway);
        _subscription.PeriodEnd.Should().Be(invoice.PeriodEnd);
    }

    [Fact]
    public void An_unpaid_current_period_earns_no_credit_and_excess_credit_is_returned()
    {
        var unpaid = ManualBilling.InvoiceUpgrade(_subscription, _pro, _basicMonthly, _proMonthly, null, Jan1, 3, currentPeriodUnpaid: true).Value!;
        unpaid.Invoice.Total.Should().Be(6_200m);

        var cheapPro = Price.Create(_pro.Id, "PKR", BillingInterval.Monthly, 3_200m).Value!;
        var generous = ManualBilling.InvoiceUpgrade(_subscription, _pro, _basicMonthly, cheapPro, null, Jan1, 3, paidForCurrentPeriod: 5_000m).Value!;
        generous.Invoice.Total.Should().Be(0m);
        generous.ExcessCredit.Should().Be(1_800m);

        ManualBilling.CompleteUpgrade(_subscription, generous.Invoice, cheapPro, null, Jan1).Should().BeNull();
        _subscription.PriceId.Should().Be(cheapPro.Id);
    }

    [Fact]
    public void A_downgrade_or_a_stopped_subscription_gets_no_upgrade_invoice()
    {
        var down = ManualBilling.InvoiceUpgrade(_subscription, _basic, _proMonthly, _basicMonthly, null, Jan1, 3);
        down.Error!.Code.Should().Be(SubscriptionErrorCodes.Conflict);

        var trial = new Subscription("org-8", _basic.Id, _basicMonthly.Id);
        ManualBilling.InvoiceUpgrade(trial, _pro, _basicMonthly, _proMonthly, null, Jan1, 3).Error!.Code
            .Should().Be(SubscriptionErrorCodes.Conflict);

        ManualBilling.InvoiceUpgrade(_subscription, _basic, _basicMonthly, _proMonthly, null, Jan1, 3).Error!.Code
            .Should().Be(SubscriptionErrorCodes.Validation, "the price is not the plan's");
    }

    [Fact]
    public void A_partial_upgrade_payment_changes_nothing()
    {
        var invoice = ManualBilling.InvoiceUpgrade(_subscription, _pro, _basicMonthly, _proMonthly, null, Jan1, 3).Value!.Invoice;

        ManualBilling.RecordUpgradePayment(_subscription, invoice, _proMonthly, null, 100m, "cash", "r-1", Jan1).IsSuccess.Should().BeFalse();

        invoice.Status.Should().Be(InvoiceStatus.Open);
        _subscription.PlanId.Should().Be(_basic.Id);
    }

    [Fact]
    public void A_provider_order_becomes_a_paid_invoice_with_its_discount_shown()
    {
        var order = Order(net: 500_000, discount: 120_000);

        var invoice = ProviderPayments.InvoiceOrder(order, _subscription, _pro).Value!;
        invoice.Total.Should().Be(5_000m);
        invoice.Lines[0].DiscountAmount.Should().Be(1_200m);
        invoice.Lines[0].DiscountLabel.Should().Be(ProviderPayments.DiscountLabel);
        invoice.MoneyBackDays.Should().Be(14);

        var payment = ProviderPayments.RecordOrder(order, invoice, PaymentProviders.Polar, "card").Value!;

        payment.NormalizedReference.Should().Be("ORD-1");
        invoice.Status.Should().Be(InvoiceStatus.Paid);
        ProviderPayments.RecordOrder(order, invoice, PaymentProviders.Polar, "card").Error!.Code.Should().Be(SubscriptionErrorCodes.Conflict);
    }

    [Fact]
    public void An_order_settles_an_invoice_only_when_it_covers_the_total()
    {
        var invoice = Invoice.Issue("org-7", _subscription.Id, "PKR", [new(InvoiceLineKind.Charge, "Pro", 1, 6_200m, 6_200m)], Jan1, Jan1, Jan1, Feb1).Value!;

        ProviderPayments.CheckOrder(Order(620_000), invoice).Should().BeNull();
        ProviderPayments.CheckOrder(Order(500_000, discount: 120_000), invoice).Should().BeNull();
        ProviderPayments.DiscountTaken(Order(500_000, discount: 200_000), invoice).Should().Be(1_200m);
        ProviderPayments.CheckOrder(Order(500_000), invoice).Should().NotBeNull();
        ProviderPayments.CheckOrder(Order(500_000) with { IsProrated = true }, invoice).Should().BeNull();
        ProviderPayments.CheckOrder(Order(0, discount: 700_000), invoice).Should().NotBeNull();
        ProviderPayments.CheckOrder(Order(620_000) with { Currency = "USD" }, invoice).Should().NotBeNull();
    }

    [Fact]
    public void A_refund_must_match_the_order_currency_and_amount()
    {
        var invoice = ProviderPayments.InvoiceOrder(Order(500_000), _subscription, _pro).Value!;
        var payment = ProviderPayments.RecordOrder(Order(500_000), invoice, PaymentProviders.Polar, "card").Value!;

        ProviderPayments.CheckRefund(Refund("ord-1", 500_000), payment).Should().BeNull();
        ProviderPayments.CheckRefund(Refund("ord-1", 500_001), payment).Should().NotBeNull();
        ProviderPayments.CheckRefund(Refund("ord-2", 100), payment).Should().NotBeNull();
        ProviderPayments.CheckRefund(Refund("ord-1", 100) with { Currency = "USD" }, payment).Should().NotBeNull();
    }

    [Fact]
    public void An_order_for_another_subscriber_is_refused()
    {
        ProviderPayments.InvoiceOrder(Order(500_000) with { SubscriberId = "org-9" }, _subscription, _pro).IsSuccess.Should().BeFalse();
    }

    [Fact]
    public void Plans_are_ordered_by_position_then_name_then_id()
    {
        var team = new Plan("Team") { Position = 2 };
        var enterprise = new Plan("Enterprise") { Position = 2 };
        var free = new Plan("free") { Position = 0 };
        var starter = new Plan("Starter") { Position = 1 };

        PricingOrder.Of([team, starter, enterprise, free]).Should().Equal(free, starter, enterprise, team);
    }

    private static ProviderOrder Order(long net, long discount = 0) =>
        new("ord-1", "sub_1", "cus_1", "org-7", net, "PKR", Jan1, Jan1, Feb1) { DiscountAmountMinor = discount };

    private static ProviderRefundReport Refund(string orderId, long amount) =>
        new("re_1", orderId, "sub_1", amount, "PKR", RefundStatus.Succeeded, Feb1);
}
