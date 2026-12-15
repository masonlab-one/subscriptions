namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>Where a subscription is in its billing state machine.</summary>
public enum SubscriptionState
{
    /// <summary>Created and awaiting a trial or a first payment.</summary>
    Incomplete = 0,

    /// <summary>In a free trial; access is full until it ends.</summary>
    Trialing = 1,

    /// <summary>Paid up; canceling sets a flag and keeps it Active until the period ends.</summary>
    Active = 2,

    /// <summary>A renewal payment failed; access continues while it is retried.</summary>
    PastDue = 3,

    /// <summary>Unpaid after a trial or past-due period; access continues until the grace ends.</summary>
    Grace = 4,

    /// <summary>Read-only until a payment or an operator unlocks it.</summary>
    Locked = 5,
}
