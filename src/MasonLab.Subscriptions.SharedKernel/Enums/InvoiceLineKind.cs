namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>What an invoice line bills or credits.</summary>
public enum InvoiceLineKind
{
    /// <summary>The unused part of the previous period, credited on a change.</summary>
    UnusedTimeCredit = 0,

    /// <summary>The subscriber's account credit applied.</summary>
    AccountCredit = 1,

    /// <summary>The price's charge for the period.</summary>
    Charge = 2,

    /// <summary>An add-on's charge.</summary>
    AddOn = 3,

    /// <summary>Usage billed beyond an included amount; nothing in this package writes it.</summary>
    Overage = 4,

    /// <summary>A reduction you add, such as a coupon; its amount is negative.</summary>
    Discount = 5,
}
