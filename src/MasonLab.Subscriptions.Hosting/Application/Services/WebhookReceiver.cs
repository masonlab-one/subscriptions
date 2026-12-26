using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Hosting.Application.Interfaces;
using MasonLab.Subscriptions.Hosting.SharedKernel.Enums;
using MasonLab.Subscriptions.Infrastructure.Payments;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Hosting.Application.Services;

/// <summary>
/// The fast part of a webhook endpoint: verify the signature, store the delivery once, hand it to the dispatcher. Call it
/// with the raw body and answer the provider at once; processing happens later.
/// </summary>
/// <param name="providers">The registered providers.</param>
/// <param name="inbox">Where deliveries are kept.</param>
/// <param name="dispatcher">What processes them.</param>
/// <param name="time">The clock.</param>
public sealed class WebhookReceiver(PaymentProviderRegistry providers, IWebhookInbox inbox, IWebhookDispatcher dispatcher, TimeProvider time)
{
    /// <summary>Verifies and stores one delivery.</summary>
    /// <param name="provider">The provider the endpoint is for.</param>
    /// <param name="delivery">The raw body and headers.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>
    /// <see cref="WebhookReceipt.Accepted"/> or <see cref="WebhookReceipt.Duplicate"/> (answer success for both); a
    /// failure when the provider is unknown or the signature does not verify (answer 401 or 400).
    /// </returns>
    public async Task<Result<WebhookReceipt>> ReceiveAsync(string provider, PaymentWebhookDelivery delivery, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        var receiver = providers.Resolve<IPaymentEventReceiver>(provider);
        if (!receiver.IsSuccess)
        {
            return Result.Failure<WebhookReceipt>(receiver.Error!);
        }

        var envelope = await receiver.Value!.VerifyWebhookAsync(delivery, cancellationToken).ConfigureAwait(false);
        if (!envelope.IsSuccess)
        {
            return Result.Failure<WebhookReceipt>(envelope.Error!);
        }

        var id = await inbox.StoreAsync(receiver.Value.Name, envelope.Value!, time.GetUtcNow().UtcDateTime, cancellationToken).ConfigureAwait(false);
        if (id is not { } stored)
        {
            return Result.Success(WebhookReceipt.Duplicate);
        }

        await dispatcher.DispatchAsync(stored, null, cancellationToken).ConfigureAwait(false);
        return Result.Success(WebhookReceipt.Accepted);
    }
}
