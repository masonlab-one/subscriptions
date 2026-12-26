using MasonLab.Subscriptions.Hosting.Application.Models;

namespace MasonLab.Subscriptions.Hosting.Application.Interfaces;

/// <summary>
/// Applies subscription reports, paid orders and disputes to local records. The default works on the EF Core tables;
/// an app with its own tables plugs in its own.
/// </summary>
public interface IProviderEventApplier
{
    /// <summary>Applies one event. Must be safe to run twice for the same event.</summary>
    /// <param name="providerEvent">The mapped event, with the subscription read back from the provider when it names one.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>What it did.</returns>
    Task<WebhookApplyResult> ApplyAsync(ProviderEvent providerEvent, CancellationToken cancellationToken = default);
}
