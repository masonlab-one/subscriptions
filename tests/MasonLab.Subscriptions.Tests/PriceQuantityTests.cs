using AwesomeAssertions;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Tests;

/// <summary>Volume steps, per-unit prices with or without bands, and overage terms: what each bills at a quantity.</summary>
public class PriceQuantityTests
{
    private static readonly Guid PlanId = Guid.NewGuid();

    [Fact]
    public void A_volume_step_bills_its_amount_at_any_quantity_and_takes_none()
    {
        var step = Price.CreateStep(PlanId, "USD", BillingInterval.Monthly, 49m, 10).Value!;

        step.PricingModel.Should().Be(PricingModel.VolumeStep);
        step.Quantity.Should().Be(10);
        step.AmountFor(null).Should().Be(49m);
        step.CheckQuantity(null).Should().BeNull();
        step.CheckQuantity(3).Should().NotBeNull();
        step.FitQuantity(5).Should().BeNull();
    }

    [Fact]
    public void A_step_below_one_unit_is_refused()
    {
        Price.CreateStep(PlanId, "USD", BillingInterval.Monthly, 49m, 0).Error.Should().NotBeNull();
    }

    [Theory]
    [InlineData(1, 10)]
    [InlineData(3, 10)]
    [InlineData(4, 15)]
    [InlineData(10, 45)]
    public void A_unit_price_bills_the_base_plus_each_unit_beyond_the_included(int units, decimal expected)
    {
        var price = PerUnit(new PriceUnitTerms(5m, 3, null, null, null, []));

        price.AmountFor(units).Should().Be(expected);
    }

    [Theory]
    [InlineData(10, 10)]
    [InlineData(11, 18)]
    [InlineData(20, 90)]
    [InlineData(21, 95)]
    [InlineData(25, 115)]
    public void Graduated_bands_bill_each_unit_at_its_own_band(int units, decimal expected)
    {
        // Ten included in the base of 10; units 11-20 at 8 and 21 onwards at 5.
        var price = PerUnit(new PriceUnitTerms(null, 10, null, null, PriceBandMode.Graduated, [new(11, 8m), new(21, 5m)]));

        price.AmountFor(units).Should().Be(expected);
    }

    [Theory]
    [InlineData(20, 90)]
    [InlineData(21, 65)]
    public void Whole_quantity_bands_bill_every_billable_unit_at_the_band_the_quantity_reaches(int units, decimal expected)
    {
        var price = PerUnit(new PriceUnitTerms(null, 10, null, null, PriceBandMode.WholeQuantity, [new(11, 8m), new(21, 5m)]));

        price.AmountFor(units).Should().Be(expected);
    }

    [Fact]
    public void The_quote_names_each_band_line()
    {
        var price = PerUnit(new PriceUnitTerms(null, 10, null, null, PriceBandMode.Graduated, [new(11, 8m), new(21, 5m)]));

        var quote = price.Quote(25);

        quote.BaseAmount.Should().Be(10m);
        quote.Lines.Should().HaveCount(2);
        quote.Lines[0].Should().Be(new PriceQuoteLine(11, 10, 8m, 80m));
        quote.Lines[1].Should().Be(new PriceQuoteLine(21, 5, 5m, 25m));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(50, true)]
    [InlineData(51, false)]
    public void Check_quantity_holds_a_quantity_between_the_fewest_and_most_units(int units, bool allowed)
    {
        var price = PerUnit(new PriceUnitTerms(5m, 0, 2, 50, null, []));

        (price.CheckQuantity(units) is null).Should().Be(allowed);
    }

    [Theory]
    [InlineData(null, 2)]
    [InlineData(1, 2)]
    [InlineData(7, 7)]
    [InlineData(80, 50)]
    public void Fit_quantity_clamps_to_the_fewest_and_most_units(int? asked, int expected)
    {
        var price = PerUnit(new PriceUnitTerms(5m, 0, 2, 50, null, []));

        price.FitQuantity(asked).Should().Be(expected);
    }

    [Fact]
    public void Bands_that_skip_the_first_billable_unit_are_refused()
    {
        var created = Price.CreatePerUnit(
            PlanId, "USD", BillingInterval.Monthly, 10m, new PriceUnitTerms(null, 10, null, null, PriceBandMode.Graduated, [new(12, 8m)]));

        created.Error.Should().NotBeNull();
    }

    [Fact]
    public void Bands_out_of_order_or_without_a_mode_are_refused()
    {
        var unordered = new PriceUnitTerms(null, 0, null, null, PriceBandMode.Graduated, [new(1, 8m), new(1, 5m)]);
        var modeless = new PriceUnitTerms(null, 0, null, null, null, [new(1, 8m)]);

        Price.CreatePerUnit(PlanId, "USD", BillingInterval.Monthly, 0m, unordered).Error.Should().NotBeNull();
        Price.CreatePerUnit(PlanId, "USD", BillingInterval.Monthly, 0m, modeless).Error.Should().NotBeNull();
    }

    private static Price PerUnit(PriceUnitTerms terms) =>
        Price.CreatePerUnit(PlanId, "USD", BillingInterval.Monthly, 10m, terms).Value!;
}
