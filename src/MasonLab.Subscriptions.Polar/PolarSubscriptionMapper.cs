using System.Text.Json;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Enums;
using static MasonLab.Subscriptions.Polar.PolarJson;

namespace MasonLab.Subscriptions.Polar;

/// <summary>Reads a Polar subscription body (a <c>GET /v1/subscriptions/{id}</c> answer or a subscription event's data).</summary>
public static class PolarSubscriptionMapper
{
    /// <summary>The subscription in this library's terms.</summary>
    /// <param name="subscription">The subscription object.</param>
    /// <returns>The state; null when it lacks its id, customer, status or current period.</returns>
    public static ProviderSubscriptionState? Map(JsonElement subscription)
    {
        if (Text(subscription, "id") is not { } id
            || Text(subscription, "customer_id") is not { } customerId
            || Text(subscription, "status") is not { } status
            || Instant(subscription, "current_period_start") is not { } start
            || Instant(subscription, "current_period_end") is not { } end)
        {
            return null;
        }

        var ended = Instant(subscription, "ended_at") is not null || status == "incomplete_expired";
        var modifiedAt = Instant(subscription, "modified_at") ?? Instant(subscription, "created_at") ?? start;
        return new ProviderSubscriptionState(
            id,
            customerId,
            SubscriberOf(subscription),
            Id(Metadata(subscription, PolarMetadata.PriceId)),
            Text(subscription, "product_id"),
            StatusOf(status),
            Flag(subscription, "cancel_at_period_end"),
            ended,
            start,
            end,
            modifiedAt)
        {
            LocalSubscriptionId = Id(Metadata(subscription, PolarMetadata.SubscriptionId)),
        };
    }

    /// <summary>Polar's status in this library's terms; an unknown status reads as incomplete.</summary>
    /// <param name="status">Polar's status string.</param>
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
}
