using System.Text.Json;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;
using static MasonLab.Subscriptions.Stripe.StripeJson;

namespace MasonLab.Subscriptions.Stripe;

/// <summary>
/// Maps a Stripe event (<c>{ "id", "type", "created", "data": { "object": … } }</c>) to <see cref="PaymentEventFacts"/>.
/// Refunds and disputes name the payment, not the invoice it paid; <see cref="StripePaymentProvider.ResolveAsync"/>
/// looks the invoice up.
/// </summary>
public static class StripeEventMapper
{
    /// <summary>The subscription events followed; the rest of <c>customer.subscription.*</c> is ignored.</summary>
    public static readonly IReadOnlySet<string> SubscriptionEvents = new HashSet<string>(StringComparer.Ordinal)
    {
        "customer.subscription.created",
        "customer.subscription.updated",
        "customer.subscription.deleted",
        "customer.subscription.paused",
        "customer.subscription.resumed",
        "customer.subscription.pending_update_applied",
        "customer.subscription.pending_update_expired",
    };

    /// <summary>The event's type, or null when the body is not a Stripe event.</summary>
    /// <param name="payload">The raw body.</param>
    /// <returns>The type.</returns>
    public static string? TypeOf(string payload)
    {
        try
        {
            var root = Parse(payload);
            return Text(root, "object") == "event" || Child(root, "data") is not null ? Text(root, "type") : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Maps the event; an event type the engine does not follow maps to <see cref="PaymentEventFacts.Ignored"/>.</summary>
    /// <param name="type">The event type.</param>
    /// <param name="payload">The raw body.</param>
    /// <returns>The facts, or a validation error for a body that cannot be read.</returns>
    public static Result<PaymentEventFacts> Map(string type, string payload)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(payload);
        JsonElement root;
        try
        {
            root = Parse(payload);
        }
        catch (JsonException)
        {
            return Unreadable(type);
        }

        if (Child(root, "data") is not { } data || Child(data, "object") is not { } item)
        {
            return Unreadable(type);
        }

        var at = Instant(root, "created") ?? DateTime.UnixEpoch;
        var facts = type switch
        {
            _ when SubscriptionEvents.Contains(type) => SubscriptionFacts(item, at),
            "invoice.paid" => OrderFacts(item, at),
            "refund.created" or "refund.updated" or "refund.failed" => RefundFacts(item, at),
            "charge.dispute.created" or "charge.dispute.updated" or "charge.dispute.closed" => DisputeFacts(item, at),
            "checkout.session.completed" or "checkout.session.async_payment_succeeded" => OneOffFacts(item, at),
            _ => PaymentEventFacts.Ignored,
        };
        return facts is null ? Unreadable(type) : Result.Success(facts);
    }

    /// <summary>Stripe's refund status in this library's terms.</summary>
    /// <param name="status">Stripe's status string.</param>
    /// <returns>The status.</returns>
    public static RefundStatus RefundStatusOf(string? status) => status switch
    {
        "succeeded" => RefundStatus.Succeeded,
        "failed" => RefundStatus.Failed,
        "canceled" => RefundStatus.Canceled,
        _ => RefundStatus.Pending,
    };

    private static PaymentEventFacts? SubscriptionFacts(JsonElement subscription, DateTime at)
    {
        var state = StripeSubscriptionMapper.Map(subscription, at);
        return state is null
            ? null
            : new PaymentEventFacts(PaymentEventKind.Subscription, state.SubscriptionId, state.SubscriberId) { Subscription = state };
    }

    private static PaymentEventFacts? OrderFacts(JsonElement invoice, DateTime at)
    {
        var details = Child(invoice, "parent") is { } parent ? Child(parent, "subscription_details") : null;
        var subscriptionId = details is { } d ? IdOf(d, "subscription") : null;
        if (subscriptionId is null)
        {
            // An invoice that no subscription raised (one you created by hand) is not a subscription order.
            return PaymentEventFacts.Ignored;
        }

        if (Text(invoice, "id") is not { } id || IdOf(invoice, "customer") is not { } customerId || Number(invoice, "amount_paid") is not { } paid)
        {
            return null;
        }

        var subscriberId = Metadata(details!.Value, StripeMetadata.SubscriberId);
        var lines = Items(invoice, "lines").ToList();
        var renewal = lines.Where(line => !IsProration(line)).Select(line => Child(line, "period")).OfType<JsonElement>().ToList();
        var periods = renewal.Count > 0 ? renewal : lines.Select(line => Child(line, "period")).OfType<JsonElement>().ToList();
        var start = periods.Select(p => Instant(p, "start")).OfType<DateTime>().DefaultIfEmpty(Instant(invoice, "period_start") ?? at).Min();
        var end = periods.Select(p => Instant(p, "end")).OfType<DateTime>().DefaultIfEmpty(Instant(invoice, "period_end") ?? at).Max();
        var paidAt = (Child(invoice, "status_transitions") is { } transitions ? Instant(transitions, "paid_at") : null) ?? at;
        var discount = Items(invoice, "total_discount_amounts").Sum(amount => Number(amount, "amount") ?? 0);
        var quantity = lines.Where(line => !IsProration(line)).Select(line => Number(line, "quantity")).FirstOrDefault(q => q is > 0 and <= int.MaxValue);
        var order = new ProviderOrder(id, subscriptionId, customerId, subscriberId, paid, Currency(invoice, "currency"), paidAt, start, end)
        {
            DiscountAmountMinor = discount,
            Quantity = quantity is { } units ? (int)units : null,
            IsProrated = Text(invoice, "billing_reason") == "subscription_update" || lines.Exists(IsProration),
            LocalSubscriptionId = Id(Metadata(details.Value, StripeMetadata.SubscriptionId)),
        };
        return new PaymentEventFacts(PaymentEventKind.OrderPaid, subscriptionId, subscriberId) { Order = order };
    }

    private static PaymentEventFacts? RefundFacts(JsonElement refund, DateTime at)
    {
        if (Text(refund, "id") is not { } id || (IdOf(refund, "payment_intent") ?? IdOf(refund, "charge")) is not { } payment
            || Number(refund, "amount") is not { } amount)
        {
            return null;
        }

        var report = new ProviderRefundReport(
            id, payment, null, amount, Currency(refund, "currency"), RefundStatusOf(Text(refund, "status")), Instant(refund, "created") ?? at);
        return new PaymentEventFacts(PaymentEventKind.Refund, null, null) { Refund = report };
    }

    private static PaymentEventFacts? DisputeFacts(JsonElement dispute, DateTime at)
    {
        if (Text(dispute, "id") is not { } id || (IdOf(dispute, "payment_intent") ?? IdOf(dispute, "charge")) is not { } payment
            || Number(dispute, "amount") is not { } amount)
        {
            return null;
        }

        var outcome = Text(dispute, "status") switch
        {
            "lost" => DisputeOutcome.Lost,

            // An inquiry closed without becoming a dispute keeps the money, as a won dispute does.
            "won" or "warning_closed" => DisputeOutcome.Won,
            _ => DisputeOutcome.Open,
        };
        var report = new ProviderDisputeReport(id, payment, null, amount, Currency(dispute, "currency"), outcome, at);
        return new PaymentEventFacts(PaymentEventKind.Dispute, null, null) { Dispute = report };
    }

    private static PaymentEventFacts? OneOffFacts(JsonElement session, DateTime at)
    {
        // A subscription checkout is followed through the subscription and invoice events.
        if (Text(session, "mode") != "payment" || Text(session, "payment_status") != "paid")
        {
            return PaymentEventFacts.Ignored;
        }

        if (Id(Metadata(session, StripeMetadata.PurchaseId)) is not { } purchaseId)
        {
            return PaymentEventFacts.Ignored;
        }

        if ((IdOf(session, "payment_intent") ?? Text(session, "id")) is not { } orderId || Number(session, "amount_total") is not { } amount)
        {
            return null;
        }

        var subscriberId = Metadata(session, StripeMetadata.SubscriberId) ?? Text(session, "client_reference_id");
        var order = new ProviderOneOffOrder(orderId, purchaseId, subscriberId, amount, Currency(session, "currency"), at)
        {
            DiscountAmountMinor = Child(session, "total_details") is { } totals ? Number(totals, "amount_discount") ?? 0 : 0,
        };
        return new PaymentEventFacts(PaymentEventKind.OneOffOrderPaid, null, subscriberId) { OneOffOrder = order };
    }

    private static bool IsProration(JsonElement line) =>
        Flag(line, "proration")
        || (Child(line, "parent") is { } parent && Child(parent, "subscription_item_details") is { } details && Flag(details, "proration"));

    private static Result<PaymentEventFacts> Unreadable(string type) =>
        Result.Failure<PaymentEventFacts>(SubscriptionError.Validation($"The {type} event body cannot be read."));
}
