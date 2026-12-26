using System.Globalization;
using System.Text.Json;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Enums;
using static MasonLab.Subscriptions.Stripe.StripeJson;

namespace MasonLab.Subscriptions.Stripe;

/// <summary>Reads a Stripe price (<c>GET /v1/prices/{id}</c> with its product and currency options expanded).</summary>
public static class StripeProductMapper
{
    /// <summary>The price as Stripe sells it now.</summary>
    /// <param name="price">The price object.</param>
    /// <returns>The product; null when it lacks its id.</returns>
    public static ProviderProduct? Map(JsonElement price)
    {
        if (Text(price, "id") is not { } id)
        {
            return null;
        }

        var product = Child(price, "product");
        var recurring = Child(price, "recurring");
        var unit = recurring is { } r ? Text(r, "interval") : null;
        var count = recurring is { } c ? (int)(Number(c, "interval_count") ?? 1) : 1;
        var archived = !Flag(price, "active") || (product is { } p && !Flag(p, "active"));
        List<ProviderProductPrice> amounts = [new(Currency(price, "currency"), Number(price, "unit_amount"))];
        if (Child(price, "currency_options") is { } options)
        {
            amounts.AddRange(options.EnumerateObject()
                .Where(option => !string.Equals(option.Name, Text(price, "currency"), StringComparison.OrdinalIgnoreCase))
                .Select(option => new ProviderProductPrice(option.Name.ToUpperInvariant(), Number(option.Value, "unit_amount"))));
        }

        return new ProviderProduct(
            id,
            (product is { } named ? Text(named, "name") : null) ?? Text(price, "nickname") ?? id,
            archived,
            recurring is not null,
            recurring is not null && count == 1 ? IntervalOf(unit) : null,
            recurring is not null ? CycleOf(unit, count) : "one-time",
            amounts);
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
