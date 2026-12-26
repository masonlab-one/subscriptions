using System.Text.Json;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Enums;
using static MasonLab.Subscriptions.Stripe.StripeJson;

namespace MasonLab.Subscriptions.Stripe;

/// <summary>Reads a Stripe subscription body (a <c>GET /v1/subscriptions/{id}</c> answer or a subscription event's object).</summary>
public static class StripeSubscriptionMapper
{
    /// <summary>The subscription in this library's terms. A subscription is read as its first item's price and quantity.</summary>
    /// <param name="subscription">The subscription object.</param>
    /// <param name="observedAt">
    /// When this state was true: Stripe keeps no last-changed time, so pass when you read it (or the event's time).
    /// </param>
    /// <returns>The state; null when it lacks its id, customer, status, item or current period.</returns>
    public static ProviderSubscriptionState? Map(JsonElement subscription, DateTime observedAt)
    {
        if (Text(subscription, "id") is not { } id
            || IdOf(subscription, "customer") is not { } customerId
            || Text(subscription, "status") is not { } status
            || Items(subscription, "items").FirstOrDefault() is not { ValueKind: JsonValueKind.Object } item)
        {
            return null;
        }

        // The period lives on each item; older API versions kept it on the subscription.
        if ((Instant(item, "current_period_start") ?? Instant(subscription, "current_period_start")) is not { } start
            || (Instant(item, "current_period_end") ?? Instant(subscription, "current_period_end")) is not { } end)
        {
            return null;
        }

        var ended = status is "canceled" or "incomplete_expired" || Instant(subscription, "ended_at") is not null;
        return new ProviderSubscriptionState(
            id,
            customerId,
            Metadata(subscription, StripeMetadata.SubscriberId),
            Id(Metadata(subscription, StripeMetadata.PriceId)),
            IdOf(item, "price"),
            StatusOf(status),
            Flag(subscription, "cancel_at_period_end") || Instant(subscription, "cancel_at") is not null,
            ended,
            start,
            end,
            DateTime.SpecifyKind(observedAt, DateTimeKind.Utc))
        {
            LocalSubscriptionId = Id(Metadata(subscription, StripeMetadata.SubscriptionId)),
            Quantity = Quantity(item),
            PendingChange = PendingOf(subscription),
        };
    }

    /// <summary>Stripe's status in this library's terms; an unknown status reads as incomplete.</summary>
    /// <param name="status">Stripe's status string.</param>
    /// <returns>The status.</returns>
    public static ProviderStatus StatusOf(string? status) => status switch
    {
        "trialing" => ProviderStatus.Trialing,
        "active" => ProviderStatus.Active,
        "past_due" => ProviderStatus.PastDue,
        "canceled" => ProviderStatus.Canceled,
        "unpaid" => ProviderStatus.Unpaid,
        "paused" => ProviderStatus.Paused,
        _ => ProviderStatus.Incomplete,
    };

    // Stripe holds a change in pending_update only while it waits for its payment.
    private static ProviderPendingChange? PendingOf(JsonElement subscription)
    {
        if (Child(subscription, "pending_update") is not { } pending)
        {
            return null;
        }

        var item = Items(pending, "subscription_items").FirstOrDefault();
        return item.ValueKind == JsonValueKind.Object
            ? new ProviderPendingChange(IdOf(item, "price"), Quantity(item), AwaitingPayment: true, Instant(pending, "expires_at"))
            : new ProviderPendingChange(null, null, AwaitingPayment: true, Instant(pending, "expires_at"));
    }

    private static int? Quantity(JsonElement item) =>
        Number(item, "quantity") is { } quantity and > 0 and <= int.MaxValue ? (int)quantity : null;
}
