using MasonLab.Subscriptions.Domain.Entities;

namespace MasonLab.Subscriptions.Application.Invoices.Models;

/// <summary>The invoice for an immediate upgrade, and the unused-time credit it could not absorb.</summary>
/// <param name="Invoice">The open, unnumbered invoice for the new price's first period.</param>
/// <param name="ExcessCredit">Unused-time credit beyond the invoice total, in major units, to keep as account credit.</param>
public sealed record UpgradeInvoice(Invoice Invoice, decimal ExcessCredit);
