namespace MasonLab.Subscriptions.Application.Entitlements.Models;

/// <summary>
/// What a subscriber's plan, add-ons and unexpired overrides entitle it to: features and a seat limit. A
/// subscriber on no plan is <see cref="Unrestricted"/>, if you choose to treat it so: nothing to enforce.
/// </summary>
/// <param name="Unrestricted">True when nothing is enforced: every feature, no seat limit.</param>
/// <param name="Features">The feature keys switched on.</param>
/// <param name="SeatLimit">The seats allowed; null for no limit.</param>
public sealed record EntitlementSet(
    bool Unrestricted,
    IReadOnlyCollection<string> Features,
    int? SeatLimit)
{
    /// <summary>Everything, nothing enforced.</summary>
    public static EntitlementSet All { get; } = new(true, [], null);

    /// <summary>Nothing at all: no feature, no seats.</summary>
    public static EntitlementSet None { get; } = new(false, [], 0);

    /// <summary>True when <paramref name="feature"/> is switched on.</summary>
    public bool Allows(string feature) => Unrestricted || Features.Contains(feature);
}
