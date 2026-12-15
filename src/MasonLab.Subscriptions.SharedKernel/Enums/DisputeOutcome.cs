namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>Where a payer's dispute stands.</summary>
public enum DisputeOutcome
{
    /// <summary>Still open.</summary>
    Open = 0,

    /// <summary>Settled in the payer's favour: the money went back to them.</summary>
    Lost = 1,

    /// <summary>Settled in the merchant's favour.</summary>
    Won = 2,
}
