namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>What a line on a plan's pricing card says about the plan.</summary>
public enum PlanLineKind
{
    /// <summary>The plan includes it (a tick).</summary>
    Included = 0,

    /// <summary>The plan leaves it out (a cross).</summary>
    Excluded = 1,

    /// <summary>The plan includes it up to a limit (for example "Up to 5 seats").</summary>
    Limit = 2,
}
