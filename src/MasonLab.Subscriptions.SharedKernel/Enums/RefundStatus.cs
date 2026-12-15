namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>Where a refund stands at the provider.</summary>
public enum RefundStatus
{
    /// <summary>Accepted, not paid out yet.</summary>
    Pending = 0,

    /// <summary>Paid back.</summary>
    Succeeded = 1,

    /// <summary>The provider could not pay it back.</summary>
    Failed = 2,

    /// <summary>Withdrawn before it was paid.</summary>
    Canceled = 3,
}
