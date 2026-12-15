namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>How much of a limit, such as the seats, a subscriber uses.</summary>
public enum UsageLevel
{
    /// <summary>Below the warning share of the limit, or no limit at all.</summary>
    Normal = 0,

    /// <summary>At or past the warning share, below the limit.</summary>
    Warning = 1,

    /// <summary>At the limit, or past it after the limit was lowered.</summary>
    Reached = 2,
}
