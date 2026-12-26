namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>Why a subscription was locked.</summary>
public enum LockReason
{
    /// <summary>The grace period ended without a payment.</summary>
    GraceEnded = 0,

    /// <summary>The period ended after the subscription was canceled.</summary>
    CanceledAtPeriodEnd = 1,

    /// <summary>A contract subscription's term ended.</summary>
    ContractTermEnded = 2,

    /// <summary>The payer won a dispute over a payment, and the app locks on a lost dispute.</summary>
    DisputeLost = 3,
}
