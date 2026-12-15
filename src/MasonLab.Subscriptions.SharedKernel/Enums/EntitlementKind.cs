namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>What an entitlement grant gives.</summary>
public enum EntitlementKind
{
    /// <summary>One feature, by key.</summary>
    Feature = 0,

    /// <summary>A seat limit (on a plan) or extra seats (on an add-on or override).</summary>
    Seats = 1,
}
