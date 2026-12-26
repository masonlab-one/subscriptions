using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Interfaces;

/// <summary>A provider that moves a running subscription to another price or quantity (upgrades, downgrades, seats).</summary>
public interface IPaymentPlanChange : IPaymentProvider
{
    /// <summary>
    /// Asks the provider to move the subscription. Your subscription follows the provider's next report, so change it
    /// only when the result is <see cref="SharedKernel.Enums.ProviderChangeStatus.Applied"/> or let the webhook do it.
    /// </summary>
    /// <param name="request">The subscription, the price and quantity, and when it is charged.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Where the change stands, or the refusal (a declined payment is a conflict).</returns>
    Task<Result<ProviderChangeResult>> ChangeSubscriptionAsync(ProviderSubscriptionChange request, CancellationToken cancellationToken = default);

    /// <summary>Withdraws a change the provider still holds (waiting for payment, or scheduled for the renewal).</summary>
    /// <param name="providerSubscriptionId">The provider's subscription id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Null on success (also when nothing was pending), else the refusal.</returns>
    Task<SubscriptionError?> CancelPendingChangeAsync(string providerSubscriptionId, CancellationToken cancellationToken = default);
}
