using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>A provider event read into this library's terms, with the state, order, refund or dispute it carries.</summary>
/// <param name="Kind">What it is about.</param>
/// <param name="ProviderSubscriptionId">The provider subscription it concerns, or null.</param>
/// <param name="SubscriberId">The subscriber the provider's customer names, or null.</param>
public sealed record PaymentEventFacts(PaymentEventKind Kind, string? ProviderSubscriptionId, string? SubscriberId)
{
    /// <summary>An event nothing follows.</summary>
    public static PaymentEventFacts Ignored { get; } = new(PaymentEventKind.Ignored, null, null);

    /// <summary>The subscription's state, on a <see cref="PaymentEventKind.Subscription"/> event whose payload carries it.</summary>
    public ProviderSubscriptionState? Subscription { get; init; }

    /// <summary>The paid order, on an <see cref="PaymentEventKind.OrderPaid"/> event.</summary>
    public ProviderOrder? Order { get; init; }

    /// <summary>The paid one-off order, on a <see cref="PaymentEventKind.OneOffOrderPaid"/> event.</summary>
    public ProviderOneOffOrder? OneOffOrder { get; init; }

    /// <summary>The refund, on a <see cref="PaymentEventKind.Refund"/> event.</summary>
    public ProviderRefundReport? Refund { get; init; }

    /// <summary>The dispute, on a <see cref="PaymentEventKind.Dispute"/> event.</summary>
    public ProviderDisputeReport? Dispute { get; init; }
}
