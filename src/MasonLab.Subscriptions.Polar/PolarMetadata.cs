namespace MasonLab.Subscriptions.Polar;

/// <summary>
/// The metadata keys a checkout stamps. Polar copies a checkout's metadata onto the subscription and orders it creates,
/// so an event finds its subscriber, price, subscription and purchase without a lookup table.
/// </summary>
public static class PolarMetadata
{
    /// <summary>The subscriber id; also the Polar customer's external id.</summary>
    public const string SubscriberId = "subscriber_id";

    /// <summary>Your price sold.</summary>
    public const string PriceId = "price_id";

    /// <summary>Your subscription the checkout pays for.</summary>
    public const string SubscriptionId = "subscription_id";

    /// <summary>Your one-off purchase the checkout pays for.</summary>
    public const string PurchaseId = "purchase_id";
}
