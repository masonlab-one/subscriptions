using MasonLab.Subscriptions.Application.Entitlements.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Application.Entitlements.Models;

/// <summary>
/// A limit the price in force sets on a scale the plan sells by, such as seats (<see cref="SeatsKey"/>). A volume step's
/// quantity, or a per-unit subscription's units, becomes the limit. <see cref="EntitlementResolver"/> reads the seats
/// scale; any other key is yours to read.
/// </summary>
/// <param name="Key">The scale, such as <see cref="SeatsKey"/>.</param>
/// <param name="Limit">The limit bought; null when the price sets none.</param>
public sealed record PlanScale(string Key, long? Limit)
{
    /// <summary>The scale key for seats.</summary>
    public const string SeatsKey = "seats";

    /// <summary>
    /// The scale a <paramref name="price"/> sets on <paramref name="key"/> for a subscription holding
    /// <paramref name="quantity"/> units: a step's quantity, a per-unit price's units, else no limit.
    /// </summary>
    public static PlanScale For(string key, Price price, int? quantity)
    {
        ArgumentNullException.ThrowIfNull(price);
        long? limit = price.PricingModel switch
        {
            PricingModel.VolumeStep => price.Quantity,
            PricingModel.PerUnit => price.FitQuantity(quantity),
            _ => null,
        };
        return new PlanScale(key, limit);
    }
}
