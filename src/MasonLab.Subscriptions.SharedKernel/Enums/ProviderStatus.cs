namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>A subscription's status as its payment provider reports it.</summary>
public enum ProviderStatus
{
    /// <summary>Not started at the provider.</summary>
    Incomplete = 0,

    /// <summary>In a trial.</summary>
    Trialing = 1,

    /// <summary>Paid up.</summary>
    Active = 2,

    /// <summary>A payment failed and is being retried.</summary>
    PastDue = 3,

    /// <summary>Canceled.</summary>
    Canceled = 4,

    /// <summary>Unpaid after the retries.</summary>
    Unpaid = 5,

    /// <summary>Paused by the subscriber or the merchant.</summary>
    Paused = 6,
}
