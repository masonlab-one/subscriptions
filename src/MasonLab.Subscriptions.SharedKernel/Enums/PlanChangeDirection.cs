namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>Whether a change moves to a dearer price (by monthly amount, a yearly one counting a twelfth) or a cheaper one.</summary>
public enum PlanChangeDirection
{
    /// <summary>Dearer per month, or the same plan billed yearly instead of monthly; may apply at once.</summary>
    Upgrade = 0,

    /// <summary>Cheaper or equal per month, or the same plan billed monthly instead of yearly; applies at the renewal.</summary>
    Downgrade = 1,
}
