using System.Collections.Frozen;
using System.Globalization;

namespace MasonLab.Subscriptions.SharedKernel.Constants;

/// <summary>ISO 4217 minor units: two for most currencies, and the exceptions listed here.</summary>
public static class CurrencyMinorUnits
{
    private static readonly FrozenSet<string> NoMinorUnit = FrozenSet.ToFrozenSet(
        ["BIF", "CLP", "DJF", "GNF", "ISK", "JPY", "KMF", "KRW", "PYG", "RWF", "UGX", "UYI", "VND", "VUV", "XAF", "XOF", "XPF"],
        StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> ThreeMinorUnits = FrozenSet.ToFrozenSet(
        ["BHD", "IQD", "JOD", "KWD", "LYD", "OMR", "TND"], StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> FourMinorUnits = FrozenSet.ToFrozenSet(["CLF", "UYW"], StringComparer.OrdinalIgnoreCase);

    /// <summary>How many minor units the currency has: 0 (JPY), 2 (USD, PKR), 3 (KWD) or 4 (CLF).</summary>
    public static int Of(string currency)
    {
        ArgumentNullException.ThrowIfNull(currency);
        return currency switch
        {
            _ when NoMinorUnit.Contains(currency) => 0,
            _ when ThreeMinorUnits.Contains(currency) => 3,
            _ when FourMinorUnits.Contains(currency) => 4,
            _ => 2,
        };
    }

    /// <summary>An amount a provider states in the currency's minor units (cents), as a decimal amount.</summary>
    public static decimal FromMinor(long minor, string currency) => minor / Scale(currency);

    /// <summary>A decimal amount in the currency's minor units, as a provider takes it; rounded to the minor unit first.</summary>
    public static long ToMinor(decimal amount, string currency) => (long)(Round(amount, currency) * Scale(currency));

    /// <summary>Rounds to the currency's minor unit, a half away from zero (never to even).</summary>
    public static decimal Round(decimal amount, string currency) => Math.Round(amount, Of(currency), MidpointRounding.AwayFromZero);

    /// <summary>
    /// The amount and code as a record states them: grouped, in minor units and the invariant culture
    /// ("209,090.70 PKR"), so every record reads the same whatever the request's culture.
    /// </summary>
    public static string FormatInvariant(decimal amount, string currency) =>
        $"{Round(amount, currency).ToString($"N{Of(currency)}", CultureInfo.InvariantCulture)} {currency}";

    /// <summary>The amount and its code as a person reads them: the currency's minor units in <paramref name="culture"/> (the current culture when null).</summary>
    public static string Format(decimal amount, string currency, IFormatProvider? culture = null) =>
        $"{Round(amount, currency).ToString($"N{Of(currency)}", culture ?? CultureInfo.CurrentCulture)} {currency}";

    private static decimal Scale(string currency) => Of(currency) switch
    {
        0 => 1m,
        3 => 1000m,
        4 => 10000m,
        _ => 100m,
    };
}
