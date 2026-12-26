namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>When a plan or quantity change made at the payment provider is charged, and when it takes effect.</summary>
public enum ProviderProration
{
    /// <summary>
    /// Takes effect now and charges the prorated difference at once; the change waits for that payment and is dropped
    /// if it never comes.
    /// </summary>
    ChargeNow = 0,

    /// <summary>Takes effect now and adds the prorated difference to the next renewal's invoice.</summary>
    NextInvoice = 1,

    /// <summary>Takes effect at the next renewal, with no proration.</summary>
    NextPeriod = 2,
}
