namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>How often a price bills.</summary>
public enum BillingInterval
{
    /// <summary>Every month, on the anchor's day (clamped to a short month's last day).</summary>
    Monthly = 0,

    /// <summary>Every twelve months.</summary>
    Yearly = 1,
}
