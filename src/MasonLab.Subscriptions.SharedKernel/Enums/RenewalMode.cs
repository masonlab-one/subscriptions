namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>When a renewal billed by hand starts its next period.</summary>
public enum RenewalMode
{
    /// <summary>At once, on the open invoice: access runs on while it is unpaid, until the overdue clock moves it.</summary>
    AtOnce = 0,

    /// <summary>
    /// When the invoice is paid: the subscription goes past due at the period's end and renews on payment. A renewal
    /// that totals zero still starts at once.
    /// </summary>
    WhenPaid = 1,
}
