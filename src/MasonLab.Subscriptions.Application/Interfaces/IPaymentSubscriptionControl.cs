using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Interfaces;

/// <summary>A provider whose running subscriptions you manage for the subscriber: the portal and cancellation.</summary>
public interface IPaymentSubscriptionControl : IPaymentProvider
{
    /// <summary>The provider's page where the subscriber manages payment methods and tax invoices.</summary>
    /// <param name="request">Whose portal, and where to return.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The portal link, or the refusal.</returns>
    Task<Result<Uri>> GetPortalLinkAsync(PaymentPortalRequest request, CancellationToken cancellationToken = default);

    /// <summary>Tells the provider to stop (or, with false, to keep) billing the subscription after its period.</summary>
    /// <param name="providerSubscriptionId">The provider's subscription id.</param>
    /// <param name="cancel">True to cancel at the period end, false to withdraw that.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Null on success, else the refusal.</returns>
    Task<SubscriptionError?> SetCancelAtPeriodEndAsync(string providerSubscriptionId, bool cancel, CancellationToken cancellationToken = default);
}
