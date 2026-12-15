namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>Why a subscriber cancels, when they say.</summary>
public enum CancellationReason
{
    /// <summary>Too expensive.</summary>
    TooExpensive = 0,

    /// <summary>Missing a feature they need.</summary>
    MissingFeature = 1,

    /// <summary>Moved to another product.</summary>
    SwitchedProduct = 2,

    /// <summary>No longer needed.</summary>
    NoLongerNeeded = 3,

    /// <summary>Pausing for a while.</summary>
    TemporaryPause = 4,

    /// <summary>Anything else; a note alone counts as this.</summary>
    Other = 5,
}
