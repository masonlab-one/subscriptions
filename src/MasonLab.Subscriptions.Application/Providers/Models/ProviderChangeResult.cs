using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>What the provider did with a plan or quantity change.</summary>
/// <param name="Status">Applied, held for payment, or scheduled for the renewal.</param>
public sealed record ProviderChangeResult(ProviderChangeStatus Status)
{
    /// <summary>Where the subscriber pays or confirms a change held for payment, when the provider offers such a page.</summary>
    public Uri? PaymentUrl { get; init; }

    /// <summary>When a held change lapses unpaid, or when a scheduled one takes effect (UTC), when the provider says.</summary>
    public DateTime? EffectiveAt { get; init; }
}
