namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>What happens to a subscription when the payer wins a dispute over one of its payments.</summary>
public enum LostDisputePolicy
{
    /// <summary>
    /// Mark the payment <see cref="PaymentStatus.DisputeLost"/> and raise its event; the subscription is left for an
    /// operator to decide.
    /// </summary>
    Flag = 0,

    /// <summary>Also lock the subscription (<see cref="LockReason.DisputeLost"/>) until it is paid or unlocked.</summary>
    Lock = 1,

    /// <summary>Also end the subscription.</summary>
    End = 2,
}
