namespace MasonLab.Subscriptions.SharedKernel.Constants;

/// <summary>
/// Payment provider names. A subscription records who collects its payments by name, so a provider package (or your own
/// code) adds one without changing this package.
/// </summary>
public static class PaymentProviders
{
    /// <summary>Payments recorded by an operator: bank transfers, wallets, cash, cheques.</summary>
    public const string Manual = "Manual";

    /// <summary>Polar (polar.sh), a merchant of record.</summary>
    public const string Polar = "Polar";

    /// <summary>Stripe (stripe.com).</summary>
    public const string Stripe = "Stripe";

    /// <summary>The longest provider name accepted.</summary>
    public const int MaxNameLength = 64;

    /// <summary>True for a name a subscription or price can record: 1 to <see cref="MaxNameLength"/> letters, digits, '-' or '_'.</summary>
    public static bool IsValidName(string? name) =>
        !string.IsNullOrEmpty(name)
        && name.Length <= MaxNameLength
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
