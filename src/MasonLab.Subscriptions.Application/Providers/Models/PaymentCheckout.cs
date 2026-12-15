namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>Where a checkout continues: the provider's hosted page, whose payment arrives as a webhook.</summary>
/// <param name="Url">The hosted checkout page; null when the payment is settled by hand.</param>
public sealed record PaymentCheckout(Uri? Url)
{
    /// <summary>The Manual answer: no page; the invoice is paid by hand.</summary>
    public static PaymentCheckout ByHand { get; } = new((Uri?)null);

    /// <summary>True when an operator records the payment against an open invoice.</summary>
    public bool SettledByHand => Url is null;
}
