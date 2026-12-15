namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>How a subscriber is billed.</summary>
public enum BillingMode
{
    /// <summary>Self-serve: prices, renewals and invoices run on their own.</summary>
    Subscription = 0,

    /// <summary>A negotiated contract: an operator sets the term and bills outside the price list.</summary>
    Contract = 1,
}
