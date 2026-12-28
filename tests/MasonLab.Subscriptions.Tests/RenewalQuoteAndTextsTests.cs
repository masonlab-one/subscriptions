using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.Application.Invoices.Models;
using MasonLab.Subscriptions.Application.Invoices.Services;
using MasonLab.Subscriptions.Application.Lifecycle.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Tests;

/// <summary>The renewal quote with an introductory price, and invoice lines in the app's own words.</summary>
public sealed class RenewalQuoteAndTextsTests
{
    private static readonly DateTime Jan1 = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Jan16 = new(2027, 1, 16, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Feb1 = new(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc);

    private static readonly InvoiceTexts Urdu = new()
    {
        Charge = (plan, _, units) => units is { } n ? $"{plan.Name} ({n} نشستیں)" : plan.Name,
        AddedUnits = (plan, _, added) => $"{plan.Name}: {added} اضافی نشستیں",
        IntroductoryPrice = "تعارفی قیمت",
        UnusedTimeCredit = "پچھلے پلان کا باقی وقت",
        AccountCredit = "اکاؤنٹ کریڈٹ",
    };

    [Fact]
    public void The_renewal_quote_bills_the_introductory_amount_with_extra_units_in_full_and_the_scheduled_units()
    {
        var (plan, price, subscription) = TeamWithIntro();
        subscription.ScheduleQuantity(6).Should().BeNull();

        var quote = BillingCycle.QuoteRenewal(subscription, price);

        (quote.Units, quote.FullAmount, quote.Amount, quote.DiscountAmount).Should().Be((6, 1_600m, 1_100m, 500m));
        (quote.IntroPeriod, quote.IntroPeriods).Should().Be((2, 2));
        ManualBilling.Renew(subscription, plan, price, Feb1, 7).Value!.Total.Should().Be(quote.Amount);
        BillingCycle.QuoteRenewal(subscription, price).Should().Be(new RenewalQuoteExpectation(6, 1_600m).FullQuote);
    }

    [Fact]
    public void Invoice_lines_take_the_apps_own_words()
    {
        var (plan, price, subscription) = TeamWithIntro(firstPeriod: false);

        var first = ManualBilling.InvoiceFirstPeriod(subscription, plan, price, Jan1, new FirstPeriodOptions(7) { CreditBalance = 100m, Texts = Urdu }).Value!;

        first.Lines.Select(line => line.Description).Should().Equal("Team (10 نشستیں)", "اکاؤنٹ کریڈٹ");
        first.Lines[0].DiscountLabel.Should().Be("تعارفی قیمت");

        ManualBilling.RecordPayment(subscription, first, first.Total, "bank", "r-1", Jan1).IsSuccess.Should().BeTrue();
        var added = ManualBilling.InvoiceAddedUnits(subscription, plan, price, 12, Jan16, new AddedUnitsOptions(7) { Texts = Urdu }).Value!;
        added.Lines[0].Description.Should().Be("Team: 2 اضافی نشستیں");

        var pro = new Plan("Pro");
        var proPrice = Price.Create(pro.Id, "PKR", BillingInterval.Monthly, 9_000m).Value!;
        var upgrade = ManualBilling.InvoiceUpgrade(subscription, pro, price, proPrice, null, Jan16, new UpgradeInvoiceOptions(7) { Texts = Urdu }).Value!;
        upgrade.Invoice.Lines.Select(line => line.Description).Should().Equal("Pro", "پچھلے پلان کا باقی وقت");
    }

    [Fact]
    public void Invoice_lines_stay_in_english_by_default()
    {
        var (plan, price, subscription) = TeamWithIntro(firstPeriod: false);

        var first = ManualBilling.InvoiceFirstPeriod(subscription, plan, price, Jan1, 7, creditBalance: 100m).Value!;

        first.Lines.Select(line => line.Description).Should().Equal("Team (Monthly)", "Account credit");
        first.Lines[0].DiscountLabel.Should().Be("Introductory price");
    }

    [Fact]
    public void Reading_products_is_a_role_of_its_own() =>
        typeof(IPaymentProducts).GetMethod(nameof(IPaymentProducts.GetProductAsync)).Should().NotBeNull();

    private static (Plan Plan, Price Price, Subscription Subscription) TeamWithIntro(bool firstPeriod = true)
    {
        var plan = new Plan("Team");
        var price = Price.CreatePerUnit(plan.Id, "PKR", BillingInterval.Monthly, 1_000m, new PriceUnitTerms(200m, 3, 1, null, null, [])).Value!;
        price.SetIntro(500m, 2, 12).Should().BeNull();
        var subscription = new Subscription("org-1", plan.Id, price.Id);
        subscription.ChangeQuantity(10).Should().BeNull();
        subscription.GrantIntro(price).Should().BeNull();
        if (firstPeriod)
        {
            var invoice = ManualBilling.InvoiceFirstPeriod(subscription, plan, price, Jan1, 7).Value!;
            ManualBilling.RecordPayment(subscription, invoice, invoice.Total, "bank", "r-0", Jan1).IsSuccess.Should().BeTrue();
        }

        return (plan, price, subscription);
    }

    private sealed record RenewalQuoteExpectation(int Units, decimal Full)
    {
        public Application.Lifecycle.Models.RenewalQuote FullQuote => new(Units, Full, Full, null, null);
    }
}
