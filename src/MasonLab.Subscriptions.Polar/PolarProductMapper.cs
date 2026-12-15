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
        var prices = live.Select(p => new ProviderProductPrice(Currency(p, "price_currency"), FixedAmountOf(p))).ToList();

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

    // Only a fixed price has one amount a checkout charges.
    private static long? FixedAmountOf(JsonElement price) =>
        Text(price, "amount_type") == FixedAmountType ? Number(price, "price_amount") : null;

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
