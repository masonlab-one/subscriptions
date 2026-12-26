namespace MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;

/// <summary>
/// The next invoice number for one prefix. Drawing a number and saving the invoice happen in one save, and the counter
/// is a concurrency token, so two workers never hand out the same number.
/// </summary>
public sealed class InvoiceSequence
{
    /// <summary>The number prefix, such as <c>INV-</c>.</summary>
    public string Prefix { get; set; } = string.Empty;

    /// <summary>The sequence the next invoice gets.</summary>
    public long Next { get; set; } = 1;
}
