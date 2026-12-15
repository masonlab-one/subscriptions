namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>What the time-driven sweep finds due. Declared most consequential first, the order a due end wins in.</summary>
public enum SubscriptionAction
{
    /// <summary>A contract's term ended: lock, with the operator to contact.</summary>
    ContractTermEnd = 0,

    /// <summary>A trial ended unpaid: Grace for the plan's grace days.</summary>
    TrialEnd = 1,

    /// <summary>A canceled subscription reached its period end: lock.</summary>
    PeriodEndCancel = 2,

    /// <summary>A grace period ended unpaid: lock.</summary>
    GraceEnd = 3,

    /// <summary>An open invoice stayed unpaid past the overdue days: PastDue, then Grace.</summary>
    Overdue = 4,

    /// <summary>A period ended: renew without payment when nothing is billed, else wait for the renewal invoice.</summary>
    Renewal = 5,

    /// <summary>A reminder that the trial ends soon; changes nothing.</summary>
    TrialEnding = 6,

    /// <summary>A reminder that the grace period ends soon; changes nothing.</summary>
    GraceEnding = 7,

    /// <summary>A reminder of a yearly renewal, or of one whose price changes; changes nothing.</summary>
    RenewalUpcoming = 8,
}
