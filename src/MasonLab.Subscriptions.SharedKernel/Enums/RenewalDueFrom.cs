namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>What a renewal invoice's due days count from.</summary>
public enum RenewalDueFrom
{
    /// <summary>From when the invoice is issued.</summary>
    IssuedAt = 0,

    /// <summary>From the start of the period it bills.</summary>
    PeriodStart = 1,
}
