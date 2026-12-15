namespace MasonLab.Subscriptions.Application.Invoices.Models;

/// <summary>
/// What an invoice charges: the price's amount, less the unused-time credit and then the account credit it can absorb.
/// The total floors at zero and the unused-time credit beyond it is <see cref="Excess"/>, to keep as account credit.
/// </summary>
/// <param name="Amount">The amount before any credit.</param>
/// <param name="UnusedTimeApplied">The unused-time credit taken off the amount.</param>
/// <param name="AccountCredit">The account credit taken off what remained.</param>
/// <param name="Excess">The unused-time credit the invoice could not absorb.</param>
public sealed record InvoiceCharge(decimal Amount, decimal UnusedTimeApplied, decimal AccountCredit, decimal Excess)
{
    /// <summary>What the subscriber pays: never below zero.</summary>
    public decimal Total => Amount - UnusedTimeApplied - AccountCredit;

    /// <summary>Applies <paramref name="unusedTimeCredit"/> first, then up to <paramref name="creditBalance"/>, to <paramref name="amount"/>.</summary>
    /// <param name="amount">The invoice amount before credit.</param>
    /// <param name="unusedTimeCredit">The credit earned from the unused part of the previous period.</param>
    /// <param name="creditBalance">The subscriber's account credit balance.</param>
    /// <returns>The composed charge.</returns>
    public static InvoiceCharge Compose(decimal amount, decimal unusedTimeCredit, decimal creditBalance)
    {
        var earned = Math.Max(unusedTimeCredit, 0m);
        var unusedTime = Math.Min(earned, amount);
        var accountCredit = Math.Min(Math.Max(creditBalance, 0m), amount - unusedTime);
        return new InvoiceCharge(amount, unusedTime, accountCredit, earned - unusedTime);
    }
}
