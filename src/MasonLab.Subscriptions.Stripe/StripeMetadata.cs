namespace MasonLab.Subscriptions.Stripe;

/// <summary>
/// The metadata keys a checkout stamps on the Checkout Session, and on the subscription or payment it creates, so an
/// event finds its subscriber, price, subscription and purchase without a lookup table.
/// </summary>
public static class StripeMetadata
{
    /// <summary>The subscriber id; also the session's <c>client_reference_id</c>.</summary>
    public const string SubscriberId = "subscriber_id";

    /// <summary>Your price sold.</summary>
    public const string PriceId = "price_id";

    /// <summary>Your subscription the checkout pays for.</summary>
    public const string SubscriptionId = "subscription_id";

    /// <summary>Your one-off purchase the checkout pays for.</summary>
    public const string PurchaseId = "purchase_id";

    /// <summary>The reason you gave for a refund, kept on the Stripe refund.</summary>
    public const string RefundReason = "reason";
}
