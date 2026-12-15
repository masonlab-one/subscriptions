namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>What a subscriber is asked to do about its billing.</summary>
public enum BillingPrompt
{
    /// <summary>Nothing: the subscription is in good standing.</summary>
    None = 0,

    /// <summary>Pay the open invoice, before the grace ends or to unlock.</summary>
    Payment = 1,

    /// <summary>The contract ended: only the operator can renew it.</summary>
    ContactOperator = 2,
}
