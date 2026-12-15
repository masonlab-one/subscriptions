namespace MasonLab.Subscriptions.Application.Invoices.Services;

/// <summary>
/// How an invoice number reads: a prefix and one sequence, padded to six digits (<c>INV-000042</c>), so numbers sort as
/// text until the millionth invoice. Draw the sequence inside the transaction that saves the invoice.
/// </summary>
public static class InvoiceNumber
{
    /// <summary>The digits the sequence is padded to.</summary>
    public const int SequenceDigits = 6;

    /// <summary>The longest prefix accepted.</summary>
    public const int MaxPrefixLength = 16;

    /// <summary>The prefix used when none is configured.</summary>
    public const string DefaultPrefix = "INV-";

    /// <summary>The number for <paramref name="sequence"/> under <paramref name="prefix"/>.</summary>
    /// <param name="prefix">A prefix that passes <see cref="IsValidPrefix"/>.</param>
    /// <param name="sequence">The next value of your sequence, from 1.</param>
    /// <returns>The invoice number.</returns>
    /// <exception cref="ArgumentException">The prefix is not valid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The sequence is below 1.</exception>
    public static string Format(string prefix, long sequence)
    {
        if (!IsValidPrefix(prefix))
        {
            throw new ArgumentException("An invoice number prefix is up to 16 ASCII letters, digits, hyphens, underscores or dots.", nameof(prefix));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(sequence, 1);
        return prefix + sequence.ToString($"D{SequenceDigits}", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>True for a prefix of at most 16 ASCII letters, digits, hyphens, underscores or dots (empty included).</summary>
    /// <param name="prefix">The prefix to check.</param>
    /// <returns>True when it can be used.</returns>
    public static bool IsValidPrefix(string? prefix) =>
        prefix is not null
        && prefix.Length <= MaxPrefixLength
        && prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
}
