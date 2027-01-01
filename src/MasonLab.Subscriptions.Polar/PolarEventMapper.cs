using System.Text.Json;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;
using static MasonLab.Subscriptions.Polar.PolarJson;

namespace MasonLab.Subscriptions.Polar;

/// <summary>
/// Reads a verified Polar webhook body (<c>{ type, timestamp, data }</c>) into <see cref="PaymentEventFacts"/>.
/// Subscription events carry the subscription's state; paid orders, refunds and disputes carry what they report.
/// </summary>
public static class PolarEventMapper
{
    private const string SubscriptionEventPrefix = "subscription.";

    private const string OrderPaidEvent = "order.paid";

    private const string SubscriptionUpdateReason = "subscription_update";

    // Sent when a refund is created, whatever its status, and when it changes; order.refunded names no refund, so it is ignored.
    private const string RefundCreatedEvent = "refund.created";

    private const string RefundUpdatedEvent = "refund.updated";

    // A refund Polar issued before a dispute escalated carries the dispute as prevented: a refund, not a chargeback.
    private const string PreventedDispute = "prevented";

    /// <summary>The event's type.</summary>
    /// <param name="payload">The raw JSON body.</param>
    /// <returns>The type; null when the body is not a Polar event.</returns>
    public static string? TypeOf(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            return Child(document.RootElement, "data") is not null ? Text(document.RootElement, "type") : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>What the event reports.</summary>
    /// <param name="type">The event type.</param>
    /// <param name="payload">The raw JSON body.</param>
    /// <returns>The facts, <see cref="PaymentEventFacts.Ignored"/> for an event nothing follows, or a validation error for a malformed body.</returns>
    public static Result<PaymentEventFacts> Map(string type, string payload)
    {
        ArgumentNullException.ThrowIfNull(type);
        try
        {
            using var document = JsonDocument.Parse(payload);
            if (Child(document.RootElement, "data") is not { } data)
            {
                return Invalid();
            }

            if (type.StartsWith(SubscriptionEventPrefix, StringComparison.Ordinal))
            {
                return MapSubscription(data);
            }

            return type switch
            {
                OrderPaidEvent => MapOrder(data),
                RefundCreatedEvent or RefundUpdatedEvent => MapRefund(data),
                _ => Result.Success(PaymentEventFacts.Ignored),
            };
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            return Invalid();
        }
    }

    private static Result<PaymentEventFacts> MapSubscription(JsonElement data)
    {
        if (Text(data, "id") is not { } subscriptionId)
        {
            return Invalid();
        }

        // The payload's state is a hint: apply the state read back with GetSubscriptionAsync, since events arrive out of order.
        return Result.Success(new PaymentEventFacts(PaymentEventKind.Subscription, subscriptionId, SubscriberOf(data))
        {
            Subscription = PolarSubscriptionMapper.Map(data),
        });
    }

    private static Result<PaymentEventFacts> MapOrder(JsonElement data)
    {
        // An unpaid order is no payment yet.
        if (!Flag(data, "paid"))
        {
            return Result.Success(PaymentEventFacts.Ignored);
        }

        if (Text(data, "subscription_id") is not { } subscriptionId)
        {
            return MapOneOffOrder(data);
        }

        if (Child(data, "subscription") is not { } period)
        {
            return Result.Success(PaymentEventFacts.Ignored);
        }

        var order = new ProviderOrder(
            Text(data, "id") ?? throw new FormatException("An order has an id."),
            subscriptionId,
            Text(data, "customer_id") ?? string.Empty,
            SubscriberOf(data),
            Number(data, "net_amount") ?? throw new FormatException("An order has a net amount."),
            Currency(data, "currency"),
            RequiredInstant(data, "created_at"),
            RequiredInstant(period, "current_period_start"),
            RequiredInstant(period, "current_period_end"))
        {
            DiscountAmountMinor = Number(data, "discount_amount") ?? 0,
            ProviderDiscountId = Text(data, "discount_id"),
            Quantity = Number(period, "seats") is { } seats and > 0 and <= int.MaxValue ? (int)seats : null,
            IsProrated = IsProration(data),
            LocalSubscriptionId = Id(Metadata(data, PolarMetadata.SubscriptionId)),
        };
        return Result.Success(new PaymentEventFacts(PaymentEventKind.OrderPaid, subscriptionId, order.SubscriberId) { Order = order });
    }

    // A one-time order with no purchase in its metadata was not checked out by this library, so it is not followed.
    private static Result<PaymentEventFacts> MapOneOffOrder(JsonElement data)
    {
        if (Id(Metadata(data, PolarMetadata.PurchaseId)) is not { } purchaseId)
        {
            return Result.Success(PaymentEventFacts.Ignored);
        }

        var order = new ProviderOneOffOrder(
            Text(data, "id") ?? throw new FormatException("An order has an id."),
            purchaseId,
            SubscriberOf(data),
            Number(data, "net_amount") ?? throw new FormatException("An order has a net amount."),
            Currency(data, "currency"),
            RequiredInstant(data, "created_at"))
        {
            DiscountAmountMinor = Number(data, "discount_amount") ?? 0,
            ProductId = Text(data, "product_id"),
            Quantity = PolarSubscriptionMapper.Seats(data),
        };
        return Result.Success(new PaymentEventFacts(PaymentEventKind.OneOffOrderPaid, null, order.SubscriberId) { OneOffOrder = order });
    }

    // A refund event: a chargeback when it carries a dispute Polar did not prevent, else the refund itself.
    private static Result<PaymentEventFacts> MapRefund(JsonElement data)
    {
        var orderId = Text(data, "order_id") ?? throw new FormatException("A refund names its order.");
        var subscriptionId = Text(data, "subscription_id");
        if (Child(data, "dispute") is { } dispute && Text(dispute, "status") != PreventedDispute)
        {
            var report = new ProviderDisputeReport(
                Text(dispute, "id") ?? throw new FormatException("A dispute has an id."),
                orderId,
                subscriptionId,
                Number(dispute, "amount") ?? throw new FormatException("A dispute has an amount."),
                Currency(dispute, "currency"),
                DisputeOutcomeOf(Text(dispute, "status")),
                RequiredInstant(dispute, "created_at"));
            return Result.Success(new PaymentEventFacts(PaymentEventKind.Dispute, subscriptionId, null) { Dispute = report });
        }

        var refund = new ProviderRefundReport(
            Text(data, "id") ?? throw new FormatException("A refund has an id."),
            orderId,
            subscriptionId,
            Number(data, "amount") ?? throw new FormatException("A refund has an amount."),
            Currency(data, "currency"),
            RefundStatusOf(Text(data, "status")),
            RequiredInstant(data, "created_at"));
        return Result.Success(new PaymentEventFacts(PaymentEventKind.Refund, subscriptionId, null) { Refund = refund });
    }

    /// <summary>Polar's refund status in this library's terms; an unknown one reads as pending.</summary>
    /// <param name="status">Polar's status string.</param>
    /// <returns>The status.</returns>
    public static RefundStatus RefundStatusOf(string? status) => status switch
    {
        "succeeded" => RefundStatus.Succeeded,
        "failed" => RefundStatus.Failed,
        "canceled" => RefundStatus.Canceled,
        _ => RefundStatus.Pending,
    };

    private static DisputeOutcome DisputeOutcomeOf(string? status) => status switch
    {
        "won" => DisputeOutcome.Won,
        "lost" => DisputeOutcome.Lost,
        _ => DisputeOutcome.Open,
    };

    // A plan switched mid-period at Polar bills its proration: the order's reason says so, or one of its lines does.
    private static bool IsProration(JsonElement order) =>
        Text(order, "billing_reason") == SubscriptionUpdateReason
        || (order.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
            && items.EnumerateArray().Any(item => Flag(item, "proration")));

    private static Result<PaymentEventFacts> Invalid() =>
        Result.Failure<PaymentEventFacts>(SubscriptionError.Validation("The webhook body is not a Polar event this library reads."));
}
