namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>What a payment does to the subscription it pays.</summary>
public enum PaymentStep
{
    /// <summary>Nothing: the period it pays is the one already running.</summary>
    None = 0,

    /// <summary>A subscription not running (awaiting its first payment, lapsed) starts a new cycle.</summary>
    Start = 1,

    /// <summary>A past-due subscription recovers, and renews too when the payment is for a later period.</summary>
    Recover = 2,

    /// <summary>A running subscription paid for a later period renews to it.</summary>
    Renew = 3,
}
