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
        var modifiedAt = ReportedAt(subscription, start);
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
            Quantity = Seats(subscription),
            PendingChange = PendingOf(subscription),
            ProviderDiscountId = Text(subscription, "discount_id"),
        };
    }

    /// <summary>When Polar ended the subscription, or null while it runs, also when it is set to cancel at the period end.</summary>
    /// <param name="subscription">The subscription object.</param>
    /// <returns>The time it ended (UTC); the time of the report when Polar names none.</returns>
    internal static DateTime? EndedAt(JsonElement subscription) =>
        Map(subscription) is { Ended: true } state ? Instant(subscription, "ended_at") ?? state.ModifiedAt : null;

    // Polar holds a change for the next period in pending_update; it never waits for a payment there, since a declined
    // charge refuses the change outright.
    private static ProviderPendingChange? PendingOf(JsonElement subscription) =>
        Child(subscription, "pending_update") is { ValueKind: JsonValueKind.Object } pending
            ? new ProviderPendingChange(Text(pending, "product_id"), Seats(pending), AwaitingPayment: false, Instant(pending, "applies_at"))
            : null;

    // Polar leaves the subscription's modified_at alone when it adds or changes a pending_update, so the report is
    // ordered by the latest of the two; otherwise a report that only schedules a change reads as one already applied.
    private static DateTime ReportedAt(JsonElement subscription, DateTime start)
    {
        var at = Instant(subscription, "modified_at") ?? Instant(subscription, "created_at") ?? start;
        if (Child(subscription, "pending_update") is { ValueKind: JsonValueKind.Object } pending)
        {
            foreach (var name in (ReadOnlySpan<string>)["created_at", "modified_at"])
            {
                if (Instant(pending, name) is { } changed && changed > at)
                {
                    at = changed;
                }
            }
        }

        return at;
    }

    /// <summary>The seats a Polar subscription, pending change or one-time order is for, or null when it names none.</summary>
    /// <param name="element">The object that carries them.</param>
    /// <returns>The seats.</returns>
    internal static int? Seats(JsonElement element) =>
        Number(element, "seats") is { } seats and > 0 and <= int.MaxValue ? (int)seats : null;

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
