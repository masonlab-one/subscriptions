namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>Where an invoice stands.</summary>
public enum InvoiceStatus
{
    /// <summary>Issued and waiting for payment.</summary>
    Open = 0,

    /// <summary>Paid in full.</summary>
    Paid = 1,

    /// <summary>Withdrawn: it will never be paid.</summary>
    Void = 2,
}
