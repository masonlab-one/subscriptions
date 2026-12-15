using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>The product a price is linked to, as its provider sells it now, so a link is checked before it is saved.</summary>
/// <param name="Id">The provider's product id.</param>
/// <param name="Name">The product name.</param>
/// <param name="IsArchived">The provider no longer sells it.</param>
/// <param name="IsRecurring">It bills every period rather than once.</param>
/// <param name="Interval">Its cycle as a <see cref="BillingInterval"/>; null for any other cycle.</param>
/// <param name="Cycle">The cycle in words (monthly, every 3 months, one-time), for a refusal that names it.</param>
/// <param name="Prices">Its live prices.</param>
public sealed record ProviderProduct(
    string Id,
    string Name,
    bool IsArchived,
    bool IsRecurring,
    BillingInterval? Interval,
    string Cycle,
    IReadOnlyList<ProviderProductPrice> Prices);
