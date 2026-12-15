using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Infrastructure.Payments.Manual;

/// <summary>
/// The Manual provider: invoices settled by hand. No hosted checkout, portal or webhooks, so its only role is a refund
/// paid out by hand under the operator's reference.
/// </summary>
public sealed class ManualPaymentProvider : IPaymentRefunds
{
    /// <inheritdoc />
    public string Name => PaymentProviders.Manual;

    /// <inheritdoc />
    public Task<Result<ProviderRefund>> RefundAsync(ProviderRefundRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.FromResult(string.IsNullOrWhiteSpace(request.PayoutReference)
            ? Result.Failure<ProviderRefund>(SubscriptionError.Validation("A refund by hand names the transfer or receipt it was paid under.", nameof(request.PayoutReference)))
            : Result.Success(new ProviderRefund(null, RefundStatus.Succeeded)));
    }
}
