using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Billing.Models;
using MasonLab.Subscriptions.Application.Invoices.Services;
using MasonLab.Subscriptions.Application.Lifecycle.Services;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Infrastructure.Payments.Manual;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Tests;

/// <summary>Billing by hand end to end: first invoice, payment, renewal, overdue, grace, lock and recovery.</summary>
public sealed class ManualBillingTests
{
    private static readonly DateTime Jan31 = new(2027, 1, 31, 9, 0, 0, DateTimeKind.Utc);

    private readonly Plan _plan = new("Pro") { GraceDays = 7, MoneyBackDays = 14 };
    private readonly Price _price;
    private readonly Subscription _subscription;

    public ManualBillingTests()
    {
        _price = Price.Create(_plan.Id, "PKR", BillingInterval.Monthly, 2_500m).Value!;
        _subscription = new Subscription("org-7", _plan.Id, _price.Id);
    }

    [Fact]
    public void The_first_invoice_starts_the_cycle_when_it_is_paid()
    {
        var invoice = ManualBilling.InvoiceFirstPeriod(_subscription, _plan, _price, Jan31, dueDays: 7).Value!;

        invoice.Status.Should().Be(InvoiceStatus.Open);
        invoice.Total.Should().Be(2_500m);
        invoice.PeriodStart.Should().Be(Jan31);
        invoice.PeriodEnd.Should().Be(new DateTime(2027, 2, 28, 9, 0, 0, DateTimeKind.Utc));
        invoice.DueAt.Should().Be(Jan31.AddDays(7));
        invoice.MoneyBackDays.Should().Be(14);
        invoice.Number.Should().BeNull();
        _subscription.State.Should().Be(SubscriptionState.Incomplete);

        var payment = ManualBilling.RecordPayment(_subscription, invoice, 2_500m, "bank transfer", " ibft-991 ", Jan31.AddDays(2)).Value!;

        payment.NormalizedReference.Should().Be("IBFT-991");
        payment.Provider.Should().Be(PaymentProviders.Manual);
        invoice.Status.Should().Be(InvoiceStatus.Paid);
        _subscription.State.Should().Be(SubscriptionState.Active);
        _subscription.PeriodEnd.Should().Be(invoice.PeriodEnd);
    }

    [Fact]
    public void A_zero_total_invoice_is_settled_without_a_payment()
    {
        var invoice = ManualBilling.InvoiceFirstPeriod(_subscription, _plan, _price, Jan31, 7, creditBalance: 2_500m).Value!;
        invoice.Total.Should().Be(0m);
        ManualBilling.RecordPayment(_subscription, invoice, 0m, "credit", "c-1", Jan31).IsSuccess.Should().BeFalse();

        ManualBilling.SettleZeroTotal(_subscription, invoice, Jan31).Should().BeNull();

        invoice.Status.Should().Be(InvoiceStatus.Paid);
        _subscription.State.Should().Be(SubscriptionState.Active);
        ManualBilling.SettleZeroTotal(_subscription, invoice, Jan31)!.Code.Should().Be(SubscriptionErrorCodes.Conflict);
    }

    [Fact]
    public void Settling_without_a_payment_is_refused_for_an_invoice_that_costs_something()
    {
        var invoice = ManualBilling.InvoiceFirstPeriod(_subscription, _plan, _price, Jan31, 7).Value!;

        ManualBilling.SettleZeroTotal(_subscription, invoice, Jan31)!.Code.Should().Be(SubscriptionErrorCodes.Validation);
        invoice.Status.Should().Be(InvoiceStatus.Open);
        _subscription.State.Should().Be(SubscriptionState.Incomplete);
    }

    [Fact]
    public void A_partial_payment_or_a_paid_invoice_is_refused_and_changes_nothing()
    {
        var invoice = ManualBilling.InvoiceFirstPeriod(_subscription, _plan, _price, Jan31, 7).Value!;

        ManualBilling.RecordPayment(_subscription, invoice, 1_000m, "cash", "r-1", Jan31).Error!.Code.Should().Be(SubscriptionErrorCodes.Validation);
        invoice.Status.Should().Be(InvoiceStatus.Open);
        _subscription.State.Should().Be(SubscriptionState.Incomplete);

        ManualBilling.RecordPayment(_subscription, invoice, 2_500m, "cash", "r-1", Jan31).IsSuccess.Should().BeTrue();
        ManualBilling.RecordPayment(_subscription, invoice, 2_500m, "cash", "r-2", Jan31).Error!.Code.Should().Be(SubscriptionErrorCodes.Conflict);
    }

    [Fact]
    public void A_renewal_keeps_access_on_an_open_invoice_then_overdue_grace_and_lock_follow()
    {
        Pay(ManualBilling.InvoiceFirstPeriod(_subscription, _plan, _price, Jan31, 7).Value!, Jan31);
        var renewalDay = _subscription.PeriodEnd;

        var renewal = ManualBilling.Renew(_subscription, _plan, _price, renewalDay, dueDays: 7).Value!;

        _subscription.State.Should().Be(SubscriptionState.Active);
        _subscription.PeriodEnd.Should().Be(new DateTime(2027, 3, 31, 9, 0, 0, DateTimeKind.Utc), "the anchor keeps the 31st");
        renewal.PeriodStart.Should().Be(renewalDay);

        var dials = BillingDials.Defaults;
        var overdueAt = renewal.DueAt.AddDays(dials.ManualOverdueDays);
        SubscriptionSchedule.DueAction(_subscription, renewal.DueAt, dials, overdueAt.AddMinutes(-1)).Should().BeNull();
        Sweep(renewal.DueAt, overdueAt).Should().Be(SubscriptionAction.Overdue);
        _subscription.State.Should().Be(SubscriptionState.PastDue);

        Sweep(renewal.DueAt, overdueAt).Should().Be(SubscriptionAction.Overdue);
        _subscription.State.Should().Be(SubscriptionState.Grace);
        _subscription.GraceEndsAt.Should().Be(overdueAt.AddDays(7));

        Sweep(renewal.DueAt, overdueAt.AddDays(7)).Should().Be(SubscriptionAction.GraceEnd);
        _subscription.State.Should().Be(SubscriptionState.Locked);
    }

    [Fact]
    public void Paying_the_overdue_renewal_recovers_a_past_due_subscription_without_a_second_renewal()
    {
        Pay(ManualBilling.InvoiceFirstPeriod(_subscription, _plan, _price, Jan31, 7).Value!, Jan31);
        var renewal = ManualBilling.Renew(_subscription, _plan, _price, _subscription.PeriodEnd, 7).Value!;
        var end = _subscription.PeriodEnd;
        _subscription.MarkPastDue().Should().BeNull();

        Pay(renewal, renewal.DueAt);

        _subscription.State.Should().Be(SubscriptionState.Active);
        _subscription.PeriodEnd.Should().Be(end);
    }

    [Fact]
    public void A_scheduled_change_is_billed_and_applied_at_renewal()
    {
        Pay(ManualBilling.InvoiceFirstPeriod(_subscription, _plan, _price, Jan31, 7).Value!, Jan31);
        var yearly = Price.Create(_plan.Id, "PKR", BillingInterval.Yearly, 25_000m).Value!;
        _subscription.ScheduleChange(yearly.Id).Should().BeNull();

        var renewal = ManualBilling.Renew(_subscription, _plan, yearly, _subscription.PeriodEnd, 7).Value!;

        renewal.Total.Should().Be(25_000m);
        _subscription.PriceId.Should().Be(yearly.Id);
        _subscription.PendingPriceId.Should().BeNull();
        _subscription.PeriodEnd.Should().Be(new DateTime(2028, 2, 29, 9, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void An_intro_price_bills_its_periods_then_the_full_amount()
    {
        _price.SetIntro(500m, 2, maxMonths: 12).Should().BeNull();
        _subscription.GrantIntro(_price).Should().BeNull();

        var first = ManualBilling.InvoiceFirstPeriod(_subscription, _plan, _price, Jan31, 7).Value!;
        Pay(first, Jan31);
        var second = ManualBilling.Renew(_subscription, _plan, _price, _subscription.PeriodEnd, 7).Value!;
        var third = ManualBilling.Renew(_subscription, _plan, _price, _subscription.PeriodEnd, 7).Value!;

        first.Total.Should().Be(500m);
        first.Lines[0].IntroPeriod.Should().Be(1);
        first.Lines[0].DiscountAmount.Should().Be(2_000m);
        second.Total.Should().Be(500m);
        second.Lines[0].IntroPeriod.Should().Be(2);
        third.Total.Should().Be(2_500m);
        third.Lines[0].IntroPeriod.Should().BeNull();
    }

    [Fact]
    public void Account_credit_comes_off_the_total_and_never_below_zero()
    {
        var invoice = ManualBilling.InvoiceFirstPeriod(_subscription, _plan, _price, Jan31, 7, creditBalance: 3_000m).Value!;

        invoice.Total.Should().Be(0m);
        invoice.Lines.Should().HaveCount(2);
        invoice.Lines[1].Kind.Should().Be(InvoiceLineKind.AccountCredit);
        invoice.Lines[1].Amount.Should().Be(-2_500m);
    }

    [Fact]
    public void Renewing_a_cancelling_or_unpaid_subscription_is_refused()
    {
        ManualBilling.Renew(_subscription, _plan, _price, Jan31, 7).Error!.Code.Should().Be(SubscriptionErrorCodes.Conflict);

        Pay(ManualBilling.InvoiceFirstPeriod(_subscription, _plan, _price, Jan31, 7).Value!, Jan31);
        ManualBilling.InvoiceFirstPeriod(_subscription, _plan, _price, Jan31, 7).Error!.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        _subscription.Cancel(Jan31.AddDays(3)).Should().BeNull();
        ManualBilling.Renew(_subscription, _plan, _price, _subscription.PeriodEnd, 7).Error!.Code.Should().Be(SubscriptionErrorCodes.Conflict);
    }

    [Fact]
    public async Task The_manual_provider_refunds_only_under_a_payout_reference()
    {
        var provider = new ManualPaymentProvider();

        (await provider.RefundAsync(new ProviderRefundRequest("r-1", 10m, "PKR", "duplicate"), TestContext.Current.CancellationToken)).Error!.Code.Should().Be(SubscriptionErrorCodes.Validation);
        var refund = await provider.RefundAsync(new ProviderRefundRequest("r-1", 10m, "PKR", "duplicate") { PayoutReference = "ibft-2" }, TestContext.Current.CancellationToken);
        refund.Value!.Status.Should().Be(RefundStatus.Succeeded);
        refund.Value.RefundId.Should().BeNull();
    }

    private void Pay(Invoice invoice, DateTime at) =>
        ManualBilling.RecordPayment(_subscription, invoice, invoice.Total, "bank transfer", $"ref-{invoice.Id}", at).IsSuccess.Should().BeTrue();

    private SubscriptionAction? Sweep(DateTime openInvoiceDueAt, DateTime now)
    {
        var action = SubscriptionSchedule.DueAction(_subscription, openInvoiceDueAt, BillingDials.Defaults, now);
        if (action is { } due)
        {
            SubscriptionSweep.Apply(_subscription, _plan, due, now).Should().BeNull();
        }

        return action;
    }
}
