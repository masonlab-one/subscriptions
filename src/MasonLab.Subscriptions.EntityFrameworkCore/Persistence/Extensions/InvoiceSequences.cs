using MasonLab.Subscriptions.Application.Invoices.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;

/// <summary>Numbers invoices from a counter kept in the same database, drawn in the same save as the invoice.</summary>
public static class InvoiceSequences
{
    /// <summary>
    /// Gives <paramref name="invoice"/> the next number for <paramref name="prefix"/> (such as <c>INV-000042</c>) and moves
    /// the counter on, both tracked in <paramref name="context"/>. Save the invoice in the same <c>SaveChangesAsync</c>.
    /// When two saves draw the same number, the second throws <see cref="DbUpdateConcurrencyException"/> (or
    /// <see cref="DbUpdateException"/> for a prefix used for the first time): run the whole unit of work again.
    /// </summary>
    /// <param name="context">Your context, with the subscription model applied.</param>
    /// <param name="invoice">An invoice without a number.</param>
    /// <param name="prefix">The number prefix (<see cref="InvoiceNumber.IsValidPrefix"/>).</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>Null on success, else the refusal.</returns>
    public static async Task<SubscriptionError?> AssignInvoiceNumberAsync(
        this DbContext context, Invoice invoice, string prefix = InvoiceNumber.DefaultPrefix, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(invoice);
        if (!InvoiceNumber.IsValidPrefix(prefix))
        {
            return SubscriptionError.Validation($"Invoice number prefix '{prefix}' is not valid.", nameof(prefix));
        }

        var sequence = await context.Set<InvoiceSequence>().FindAsync([prefix], cancellationToken).ConfigureAwait(false);
        if (sequence is null)
        {
            sequence = new InvoiceSequence { Prefix = prefix };
            context.Add(sequence);
        }

        if (invoice.AssignNumber(InvoiceNumber.Format(prefix, sequence.Next)) is { } refused)
        {
            return refused;
        }

        sequence.Next++;
        return null;
    }
}
