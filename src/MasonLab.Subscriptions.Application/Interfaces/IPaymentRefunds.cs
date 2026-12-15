using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Interfaces;

/// <summary>A provider that pays a payment back when you ask it to.</summary>
public interface IPaymentRefunds : IPaymentProvider
{
    /// <summary>Pays part or all of a payment back to its own method.</summary>
    /// <param name="request">What to refund.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The provider's refund, or the refusal.</returns>
    Task<Result<ProviderRefund>> RefundAsync(ProviderRefundRequest request, CancellationToken cancellationToken = default);
}
