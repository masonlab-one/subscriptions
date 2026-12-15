namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>What a subscriber may do under its subscription, derived from the subscription's state.</summary>
public enum AccessState
{
    /// <summary>Everything its plan entitles.</summary>
    Full = 0,

    /// <summary>Everything, with a payment warning, until the grace ends.</summary>
    Grace = 1,

    /// <summary>Read-only.</summary>
    Locked = 2,
}
