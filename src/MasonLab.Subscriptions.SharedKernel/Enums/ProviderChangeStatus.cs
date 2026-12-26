namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>Where a plan or quantity change sent to the payment provider stands.</summary>
public enum ProviderChangeStatus
{
    /// <summary>The provider applied it; its next report carries the new price and quantity.</summary>
    Applied = 0,

    /// <summary>
    /// The provider holds it until the subscriber pays the prorated charge (a declined card, or a bank asking them to
    /// confirm); it lapses unpaid at the time the result gives.
    /// </summary>
    AwaitingPayment = 1,

    /// <summary>The provider applies it at the next renewal.</summary>
    Scheduled = 2,
}
