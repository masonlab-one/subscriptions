namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>What a subscriber's plan or interval change does.</summary>
public enum PlanChangeOutcome
{
    /// <summary>Apply the new price now: during a trial or before the first payment.</summary>
    Applied = 0,

    /// <summary>Bill the upgrade now; the new price and a fresh cycle start once it is paid.</summary>
    AwaitingPayment = 1,

    /// <summary>Schedule the change for the next renewal.</summary>
    Scheduled = 2,

    /// <summary>Withdraw the scheduled change: the current price was chosen again.</summary>
    Cleared = 3,
}
