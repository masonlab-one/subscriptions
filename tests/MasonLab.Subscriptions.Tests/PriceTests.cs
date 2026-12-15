using AwesomeAssertions;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Tests;

/// <summary>A price's amount, currency and interval are fixed at creation; archiving retires it without touching them.</summary>
public class PriceTests
{
    private static readonly Guid PlanId = Guid.NewGuid();

    [Fact]
    public void A_new_price_carries_what_it_was_created_with_and_is_live()
    {
        var price = NewPrice(amount: 12.5m, currency: "usd");

        price.PlanId.Should().Be(PlanId);
        price.Currency.Should().Be("USD");
        price.Interval.Should().Be(BillingInterval.Monthly);
        price.Amount.Should().Be(12.5m);
        price.IsArchived.Should().BeFalse();
        price.ProviderPriceIds.Should().BeEmpty();
    }

    [Theory]
    [InlineData(nameof(Price.Amount))]
    [InlineData(nameof(Price.Currency))]
    [InlineData(nameof(Price.Interval))]
    [InlineData(nameof(Price.PlanId))]
    public void What_was_agreed_cannot_be_changed_from_outside(string property)
    {
        var setter = typeof(Price).GetProperty(property)!.GetSetMethod(nonPublic: true);

        setter.Should().NotBeNull("EF materializes it");
        setter.IsPublic.Should().BeFalse($"{property} is fixed once the price exists");
    }

    [Fact]
    public void Create_is_the_only_way_to_a_new_price()
    {
        typeof(Price).GetConstructors().Should().BeEmpty("Create checks the terms before a price exists");
    }

    [Fact]
    public void Archive_retires_the_price_and_keeps_its_amount()
    {
        var price = NewPrice();

        price.Archive();

        price.IsArchived.Should().BeTrue();
        price.Amount.Should().Be(10m);
    }

    [Theory]
    [InlineData("US")]
    [InlineData("USDT")]
    [InlineData("U$D")]
    [InlineData("")]
    public void A_currency_that_is_not_three_letters_is_refused(string currency)
    {
        AssertRefused(Create(currency: currency));
    }

    [Fact]
    public void A_negative_amount_is_refused()
    {
        AssertRefused(Create(amount: -1m));
    }

    [Fact]
    public void Provider_ids_are_kept_per_provider()
    {
        var price = NewPrice();

        price.SetProviderPriceIds(new Dictionary<string, string> { ["Polar"] = "price_123" }).Should().BeNull();

        price.ProviderPriceIds.Should().ContainKey("Polar").WhoseValue.Should().Be("price_123");
        price.SetProviderPriceIds(new Dictionary<string, string> { ["Manual"] = "x" })!.Code.Should().Be(SubscriptionErrorCodes.Validation);
    }

    [Fact]
    public void A_one_off_price_bills_once_and_takes_no_intro()
    {
        var price = Price.CreateOneOff(PlanId, "USD", 49m).Value!;

        price.IsOneOff.Should().BeTrue();
        price.PricingModel.Should().Be(PricingModel.OneOff);
        price.BillsEvery.Should().BeNull();
        price.SetIntro(10m, 1, maxMonths: 12)!.Code.Should().Be(SubscriptionErrorCodes.Validation);
    }

    [Fact]
    public void A_recurring_price_bills_every_interval()
    {
        var price = NewPrice();

        price.IsOneOff.Should().BeFalse();
        price.BillsEvery.Should().Be(BillingInterval.Monthly);
    }

    private static void AssertRefused(Result<Price> created)
    {
        created.IsSuccess.Should().BeFalse();
        created.Value.Should().BeNull();
        created.Error!.Code.Should().Be(SubscriptionErrorCodes.Validation);
    }

    private static Result<Price> Create(decimal amount = 10m, string currency = "USD") =>
        Price.Create(PlanId, currency, BillingInterval.Monthly, amount);

    private static Price NewPrice(decimal amount = 10m, string currency = "USD")
    {
        var created = Create(amount, currency);
        created.IsSuccess.Should().BeTrue();
        return created.Value!;
    }
}
