namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>What a provider event is about.</summary>
public enum PaymentEventKind
{
    /// <summary>Nothing the subscription follows (a checkout opened, a benefit granted).</summary>
    Ignored = 0,

    /// <summary>The provider's subscription changed: read its current state and apply it.</summary>
    Subscription = 1,

    /// <summary>A subscription order was paid: a payment against the period it bills.</summary>
    OrderPaid = 2,

    /// <summary>A payment was refunded at the provider.</summary>
    Refund = 3,

    /// <summary>A payer disputed a payment with their bank (a chargeback), or the dispute was settled.</summary>
    Dispute = 4,

    /// <summary>A one-off purchase's order was paid.</summary>
    OneOffOrderPaid = 5,
}
