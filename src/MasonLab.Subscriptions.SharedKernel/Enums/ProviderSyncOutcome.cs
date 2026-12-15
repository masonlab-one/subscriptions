namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>What applying a provider's subscription state did.</summary>
public enum ProviderSyncOutcome
{
    /// <summary>The subscription moved to follow the provider.</summary>
    Changed = 0,

    /// <summary>Already in step.</summary>
    Unchanged = 1,

    /// <summary>The provider and the subscription disagree in a way this mode does not apply; record it for a person.</summary>
    Drift = 2,
}
