using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Hosting.Application.Models;

/// <summary>What sweeping one subscription did.</summary>
/// <param name="Action">The action that was due, or null when nothing was.</param>
/// <param name="Refused">The engine's refusal of that action, if it refused.</param>
public sealed record SweepStep(SubscriptionAction? Action, SubscriptionError? Refused = null)
{
    /// <summary>Nothing was due (or the subscription was gone or no longer claimed).</summary>
    public static SweepStep Nothing { get; } = new(Action: null);
}
