using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Invoices.Models;
using MasonLab.Subscriptions.Application.Plans.Services;
using MasonLab.Subscriptions.SharedKernel.Constants;

namespace MasonLab.Subscriptions.Tests;

/// <summary>
/// An immediate upgrade's unused-time credit: the current price's share of time left, rounded half away from zero to
/// the minor unit; an invoice absorbing it floors at zero and keeps the excess as account credit.
/// </summary>
public sealed class ProrationTests
{
    private static readonly DateTime Start = new(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime End = Start.AddDays(30);

    [Fact]
    public void Halfway_through_a_period_half_of_the_price_is_credited()
    {
        Proration.UnusedTimeCredit(10m, "USD", Start, End, Start.AddDays(15)).Should().Be(5m);
    }

    [Fact]
    public void On_day_ten_of_thirty_twenty_thirtieths_are_credited()
    {
        Proration.UnusedTimeCredit(30m, "USD", Start, End, Start.AddDays(10)).Should().Be(20m);
        Proration.UnusedTimeCredit(10m, "USD", Start, End, Start.AddDays(10)).Should().Be(6.67m, "6.666... rounds up at the cent");
    }

    [Fact]
    public void A_two_decimal_currency_rounds_a_half_cent_away_from_zero()
    {
        // 0.25 x 0.5 = 0.125: banker's rounding would give 0.12.
        Proration.UnusedTimeCredit(0.25m, "USD", Start, End, Start.AddDays(15)).Should().Be(0.13m);
    }

    [Fact]
    public void A_zero_decimal_currency_rounds_to_whole_units_away_from_zero()
    {
        // 25 x 0.5 = 12.5: banker's rounding would give 12.
        Proration.UnusedTimeCredit(25m, "JPY", Start, End, Start.AddDays(15)).Should().Be(13m);
        Proration.UnusedTimeCredit(1000m, "jpy", Start, End, Start.AddDays(10)).Should().Be(667m);
        CurrencyMinorUnits.Of("KWD").Should().Be(3);
        CurrencyMinorUnits.Of("PKR").Should().Be(2);
    }

    [Fact]
    public void Nothing_is_credited_for_an_ended_period_a_free_price_or_an_empty_period()
    {
        Proration.UnusedTimeCredit(10m, "USD", Start, End, End.AddDays(1)).Should().Be(0m);
        Proration.UnusedTimeCredit(0m, "USD", Start, End, Start.AddDays(1)).Should().Be(0m);
        Proration.UnusedTimeCredit(10m, "USD", Start, Start, Start).Should().Be(0m);
        Proration.UnusedTimeCredit(10m, "USD", Start, End, Start.AddDays(-5)).Should().Be(10m, "never more than the whole period");
    }

    [Fact]
    public void The_credit_comes_off_the_invoice_then_the_account_credit_and_the_total_never_goes_below_zero()
    {
        var charge = InvoiceCharge.Compose(30m, unusedTimeCredit: 5m, creditBalance: 100m);

        charge.UnusedTimeApplied.Should().Be(5m);
        charge.AccountCredit.Should().Be(25m);
        charge.Total.Should().Be(0m);
        charge.Excess.Should().Be(0m);
    }

    [Fact]
    public void A_credit_larger_than_the_invoice_floors_it_at_zero_and_keeps_the_excess()
    {
        var charge = InvoiceCharge.Compose(30m, unusedTimeCredit: 96m, creditBalance: 10m);

        charge.UnusedTimeApplied.Should().Be(30m);
        charge.AccountCredit.Should().Be(0m, "the invoice is already covered");
        charge.Total.Should().Be(0m);
        charge.Excess.Should().Be(66m);
    }
}
