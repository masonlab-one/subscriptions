using System.Globalization;
using System.Text.Json;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Enums;
using static MasonLab.Subscriptions.Polar.PolarJson;

namespace MasonLab.Subscriptions.Polar;

/// <summary>
/// Reads a Polar product body. Every live price is kept, a non-fixed one without an amount, so a product that could
/// charge a buyer something else than your price is visible before a link to it is saved.
/// </summary>
public static class PolarProductMapper
{
    private const string FixedAmountType = "fixed";
    private const string SeatAmountType = "seat_based";

    /// <summary>The product in this library's terms.</summary>
    /// <param name="product">The product object.</param>
    /// <returns>The product; null when the body has no id.</returns>
    public static ProviderProduct? Map(JsonElement product)
    {
        if (Text(product, "id") is not { } id)
        {
            return null;
        }

        var recurring = Flag(product, "is_recurring");
        var count = (int)(Number(product, "recurring_interval_count") ?? 1);
        var live = product.TryGetProperty("prices", out var all) && all.ValueKind == JsonValueKind.Array
            ? all.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object && !Flag(p, "is_archived")).ToList()
            : [];
        var prices = live.Select(PriceOf).ToList();

        // A legacy recurring product states its cycle on each price rather than on the product.
        var unit = Text(product, "recurring_interval") ?? live.Select(p => Text(p, "recurring_interval")).FirstOrDefault(u => u is not null);
        return new ProviderProduct(
            id,
            Text(product, "name") ?? id,
            Flag(product, "is_archived"),
            recurring,
            recurring && count == 1 ? IntervalOf(unit) : null,
            recurring ? CycleOf(unit, count) : "one-time",
            prices);
    }

    private static ProviderProductPrice PriceOf(JsonElement price)
    {
        var currency = Currency(price, "price_currency");
        var type = Text(price, "amount_type");
        if (type == FixedAmountType)
        {
            return new ProviderProductPrice(currency, Number(price, "price_amount"));
        }

        if (type != SeatAmountType || Child(price, "seat_tiers") is not { ValueKind: JsonValueKind.Object } seats)
        {
            return new ProviderProductPrice(currency, null);
        }

        var tiers = seats.TryGetProperty("tiers", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(TierOf).OfType<ProviderSeatTier>().OrderBy(t => t.MinSeats).ToList()
            : [];

        // One band means one amount per seat, which a per-unit price can be compared with.
        return new ProviderProductPrice(currency, tiers.Count == 1 ? tiers[0].AmountPerSeatMinor : null)
        {
            SeatTiers = tiers,
            GraduatedSeatTiers = Text(seats, "seat_tier_type") == "graduated",
        };
    }

    private static ProviderSeatTier? TierOf(JsonElement tier)
    {
        if (Number(tier, "min_seats") is not { } min || min is < 0 or > int.MaxValue || Number(tier, "price_per_seat") is not { } amount)
        {
            return null;
        }

        int? top = Number(tier, "max_seats") is { } max and <= int.MaxValue ? (int)max : null;
        return new ProviderSeatTier((int)min, top, amount);
    }

    private static BillingInterval? IntervalOf(string? unit) => unit switch
    {
        "month" => BillingInterval.Monthly,
        "year" => BillingInterval.Yearly,
        _ => null,
    };

    private static string CycleOf(string? unit, int count) => (unit, count) switch
    {
        ("day", 1) => "daily",
        ("week", 1) => "weekly",
        ("month", 1) => "monthly",
        ("year", 1) => "yearly",
        (null, _) => "recurring",
        _ => string.Create(CultureInfo.InvariantCulture, $"every {count} {unit}s"),
    };
}
