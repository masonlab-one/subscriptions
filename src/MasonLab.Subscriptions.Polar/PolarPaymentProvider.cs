using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Application.Providers.Services;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MasonLab.Subscriptions.Polar;

/// <summary>
/// Polar as a payment provider. A subscriber is one Polar customer whose external id is the subscriber id, and every
/// checkout stamps the subscriber, price and subscription (or purchase) as metadata, which Polar copies onto the
/// subscription and orders, so each event finds its records.
/// </summary>
/// <remarks>
/// A POST is never retried: Polar takes no idempotency key, so a retried checkout or refund can happen twice.
/// <see cref="PolarResilience"/> retries reads once and answers a 429 at once with the time to call again.
/// </remarks>
public sealed partial class PolarPaymentProvider : IPaymentCheckout, IPaymentEventReceiver, IPaymentSubscriptionControl, IPaymentRefunds
{
    /// <summary>The header carrying <see cref="PolarOptions.ApiVersion"/>.</summary>
    public const string VersionHeader = "Polar-Version";

    private static int _deprecationReported;

    private readonly HttpClient _http;
    private readonly IOptionsMonitor<PolarOptions> _options;
    private readonly TimeProvider _time;
    private readonly ILogger<PolarPaymentProvider> _logger;

    /// <summary>Creates the provider over a typed <see cref="HttpClient"/>.</summary>
    /// <param name="http">The HTTP client (register with <see cref="Microsoft.Extensions.DependencyInjection.PolarServiceCollectionExtensions.AddPolarPayments"/>).</param>
    /// <param name="options">The settings, read on every call so rotated secrets apply at once.</param>
    /// <param name="time">The clock, for webhook timestamps.</param>
    /// <param name="logger">The logger.</param>
    public PolarPaymentProvider(HttpClient http, IOptionsMonitor<PolarOptions> options, TimeProvider time, ILogger<PolarPaymentProvider> logger)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public string Name => PolarOptions.ProviderName;

    private PolarOptions Options => _options.CurrentValue;

    /// <inheritdoc />
    public Task<Result<PaymentCheckout>> CreateCheckoutAsync(PaymentCheckoutRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var metadata = Stamp(request.SubscriberId);
        metadata[PolarMetadata.PriceId] = request.PriceId.ToString();
        metadata[PolarMetadata.SubscriptionId] = request.SubscriptionId.ToString();
        var body = CheckoutBody(request.SubscriberId, request.ProviderPriceId, request.Currency, request.CustomerName, request.CustomerEmail, request.ReturnUrl, metadata);
        if (request.ProviderDiscountId is { Length: > 0 } discount)
        {
            body["discount_id"] = discount;
        }

        return CheckoutAsync("checkout", request.SubscriberId, request.CustomerName, body, cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<PaymentCheckout>> CreateOneOffCheckoutAsync(OneOffCheckoutRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var metadata = Stamp(request.SubscriberId);
        metadata[PolarMetadata.PriceId] = request.PriceId.ToString();
        metadata[PolarMetadata.PurchaseId] = request.PurchaseId.ToString();
        var body = CheckoutBody(request.SubscriberId, request.ProviderPriceId, request.Currency, request.CustomerName, request.CustomerEmail, request.ReturnUrl, metadata);
        return CheckoutAsync("one-off checkout", request.SubscriberId, request.CustomerName, body, cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<ProviderProduct>> GetProductAsync(string providerPriceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerPriceId);
        return CallAsync("product read", async ct =>
        {
            var response = await SendAsync(HttpMethod.Get, "v1/products/" + Uri.EscapeDataString(providerPriceId), null, ct).ConfigureAwait(false);
            if (response.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return Result.Failure<ProviderProduct>(SubscriptionError.ProviderSetup(
                    "Polar refused to read the product; the access token needs the products:read scope."));
            }

            return Read(response, "product read", PolarProductMapper.Map);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Result<PaymentWebhookEnvelope> VerifyWebhook(PaymentWebhookDelivery delivery)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        var options = Options;
        if (string.IsNullOrWhiteSpace(options.WebhookSecret))
        {
            // Never accept an unsigned delivery: without a secret nothing verifies.
            LogNoWebhookSecret(_logger);
            return Result.Failure<PaymentWebhookEnvelope>(SubscriptionError.Unauthorized("The webhook signature did not verify."));
        }

        List<byte[]> keys = [PolarWebhookVerifier.KeyFor(options.WebhookSecret.Trim(), options.WebhookSecretCreatedAt)];
        if (!string.IsNullOrWhiteSpace(options.PreviousWebhookSecret))
        {
            keys.AddRange(PolarWebhookVerifier.KeysForPrevious(options.PreviousWebhookSecret.Trim()));
        }

        var tolerance = options.WebhookTolerance > TimeSpan.Zero ? options.WebhookTolerance : TimeSpan.FromSeconds(1);
        if (PolarWebhookVerifier.Verify(keys, tolerance, delivery.Headers, delivery.Body.Span, _time.GetUtcNow()) is { } refused)
        {
            return Result.Failure<PaymentWebhookEnvelope>(refused);
        }

        var payload = Encoding.UTF8.GetString(delivery.Body.Span);
        return PolarEventMapper.TypeOf(payload) is { } type
            ? Result.Success(new PaymentWebhookEnvelope(PolarWebhookVerifier.Header(delivery.Headers, PolarWebhookVerifier.IdHeader)!, type, payload))
            : Result.Failure<PaymentWebhookEnvelope>(SubscriptionError.Validation("The webhook body is not a Polar event."));
    }

    /// <inheritdoc />
    public Result<PaymentEventFacts> MapEvent(PaymentWebhookEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return PolarEventMapper.Map(envelope.EventType, envelope.Payload);
    }

    /// <inheritdoc />
    public Task<Result<ProviderSubscriptionState>> GetSubscriptionAsync(string providerSubscriptionId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerSubscriptionId);
        return CallAsync("subscription read", async ct =>
        {
            var response = await SendAsync(HttpMethod.Get, "v1/subscriptions/" + Uri.EscapeDataString(providerSubscriptionId), null, ct).ConfigureAwait(false);
            return Read(response, "subscription read", PolarSubscriptionMapper.Map);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<Uri>> GetPortalLinkAsync(PaymentPortalRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CallAsync("portal", async ct =>
        {
            var body = new JsonObject
            {
                ["external_customer_id"] = request.SubscriberId,
                ["return_url"] = request.ReturnUrl.AbsoluteUri,
            };
            var response = await SendAsync(HttpMethod.Post, "v1/customer-sessions/", body, ct).ConfigureAwait(false);
            return Read(response, "portal", session => UrlOf(session, "customer_portal_url"));
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<SubscriptionError?> SetCancelAtPeriodEndAsync(string providerSubscriptionId, bool cancel, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerSubscriptionId);
        var result = await CallAsync("cancel", async ct =>
        {
            var body = new JsonObject { ["cancel_at_period_end"] = cancel };
            var response = await SendAsync(HttpMethod.Patch, "v1/subscriptions/" + Uri.EscapeDataString(providerSubscriptionId), body, ct).ConfigureAwait(false);
            return Read(response, "cancel", PolarSubscriptionMapper.Map);
        }, cancellationToken).ConfigureAwait(false);
        return result.Error;
    }

    /// <inheritdoc />
    public Task<Result<ProviderRefund>> RefundAsync(ProviderRefundRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Amount <= 0)
        {
            return Task.FromResult(Result.Failure<ProviderRefund>(SubscriptionError.Validation("A refund is for a positive amount.", nameof(request.Amount))));
        }

        return CallAsync("refund", async ct =>
        {
            var body = new JsonObject
            {
                ["order_id"] = request.PaymentReference,
                ["amount"] = CurrencyMinorUnits.ToMinor(request.Amount, request.Currency),
                ["reason"] = "other",
                ["comment"] = request.Reason,
            };
            var response = await SendAsync(HttpMethod.Post, "v1/refunds/", body, ct).ConfigureAwait(false);
            if (response.Status == HttpStatusCode.Forbidden)
            {
                // Polar answers 403 for an order it has already refunded in full.
                return Result.Failure<ProviderRefund>(SubscriptionError.Conflict("Polar has already refunded this order."));
            }

            return Read(response, "refund", refund => PolarJson.Text(refund, "id") is { Length: > 0 } id
                ? new ProviderRefund(id, PolarEventMapper.RefundStatusOf(PolarJson.Text(refund, "status")))
                : null);
        }, cancellationToken);
    }

    // The checkout's metadata, copied by Polar onto the subscription and its orders.
    private static Dictionary<string, string> Stamp(string subscriberId) => new(StringComparer.Ordinal) { [PolarMetadata.SubscriberId] = subscriberId };

    private static JsonObject Metadata(Dictionary<string, string> values)
    {
        var metadata = new JsonObject();
        foreach (var pair in values)
        {
            metadata[pair.Key] = pair.Value;
        }

        return metadata;
    }

    private static Uri? UrlOf(JsonElement body, string name) =>
        PolarJson.Text(body, name) is { Length: > 0 } url && Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri : null;

    private JsonObject CheckoutBody(
        string subscriberId,
        string providerPriceId,
        string currency,
        string customerName,
        string? customerEmail,
        Uri returnUrl,
        Dictionary<string, string> metadata)
    {
        var body = new JsonObject
        {
            ["products"] = new JsonArray(providerPriceId),

            // Pinned to the price's currency: left to Polar, a checkout is presented in the buyer's currency, where a
            // product with no price in it could sell for nothing.
            ["currency"] = currency.ToLowerInvariant(),
            ["external_customer_id"] = subscriberId,
            ["customer_name"] = customerName,
            ["is_business_customer"] = Options.BusinessCustomers,

            // Your engine owns trials and discounts; Polar's own would bypass them.
            ["allow_trial"] = false,
            ["allow_discount_codes"] = false,
            ["success_url"] = returnUrl.AbsoluteUri,
            ["return_url"] = returnUrl.AbsoluteUri,
            ["metadata"] = Metadata(metadata),
            ["customer_metadata"] = Metadata(Stamp(subscriberId)),
        };
        if (!string.IsNullOrWhiteSpace(customerEmail))
        {
            body["customer_email"] = customerEmail;
        }

        return body;
    }

    private Task<Result<PaymentCheckout>> CheckoutAsync(string operation, string subscriberId, string customerName, JsonObject body, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriberId);
        return CallAsync(operation, async ct =>
        {
            // A returning subscriber already has a customer: its name follows yours. A new one is created by the checkout.
            var customer = new JsonObject { ["name"] = customerName, ["metadata"] = Metadata(Stamp(subscriberId)) };
            var refreshed = await SendAsync(HttpMethod.Patch, "v1/customers/external/" + Uri.EscapeDataString(subscriberId), customer, ct).ConfigureAwait(false);
            if (refreshed.Status != HttpStatusCode.NotFound && ErrorFor("customer update", refreshed) is { } refused)
            {
                return Result.Failure<PaymentCheckout>(refused);
            }

            var response = await SendAsync(HttpMethod.Post, "v1/checkouts/", body, ct).ConfigureAwait(false);
            return Read(response, operation, checkout => UrlOf(checkout, "url") is { } url ? new PaymentCheckout(url) : null);
        }, cancellationToken);
    }

    private async Task<PolarResponse> SendAsync(HttpMethod method, string path, JsonObject? body, CancellationToken ct)
    {
        var options = Options;
        using var request = new HttpRequestMessage(method, new Uri(options.ResolveBaseAddress(), path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.AccessToken);
        request.Headers.TryAddWithoutValidation(VersionHeader, string.IsNullOrWhiteSpace(options.ApiVersion) ? PolarOptions.DefaultApiVersion : options.ApiVersion);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        }

        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        ReportDeprecation(response, options.ApiVersion);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var retryAfter = response.Headers.TryGetValues(ProviderRetryAfter.Header, out var values) ? values.FirstOrDefault() : null;
        return new PolarResponse(response.StatusCode, text, retryAfter);
    }

    // A success body read by the mapper; a refusal answered as the caller's to fix, an outage as unavailable.
    private Result<T> Read<T>(PolarResponse response, string operation, Func<JsonElement, T?> map)
    {
        if (ErrorFor(operation, response) is { } error)
        {
            return Result.Failure<T>(error);
        }

        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrEmpty(response.Body) ? "{}" : response.Body);
            if (map(document.RootElement) is { } value)
            {
                return Result.Success(value);
            }
        }
        catch (JsonException)
        {
            // Falls through: a 2xx answer that is not the expected body.
        }

        LogUnreadable(_logger, operation);
        return Result.Failure<T>(SubscriptionError.ProviderUnavailable("Polar answered with a body this library cannot read."));
    }

    private SubscriptionError? ErrorFor(string operation, PolarResponse response)
    {
        var status = (int)response.Status;
        if (status is >= 200 and < 300)
        {
            return null;
        }

        LogRefused(_logger, operation, status);
        return response.Status switch
        {
            HttpStatusCode.UnprocessableEntity => PolarRefusal.ErrorFor(response.Body),
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                SubscriptionError.ProviderSetup("Polar refused the access token; check the token and its scopes."),
            HttpStatusCode.NotFound => SubscriptionError.NotFound("Polar has no such object."),
            HttpStatusCode.TooManyRequests => SubscriptionError.ProviderUnavailable("Polar is throttling calls; try again later.") with
            {
                RetryAt = ProviderRetryAfter.Until(response.RetryAfter, _time.GetUtcNow().UtcDateTime),
            },
            _ when status >= 500 => SubscriptionError.ProviderUnavailable("Polar is unavailable; try again later.") with
            {
                RetryAt = response.RetryAfter is null ? null : ProviderRetryAfter.Until(response.RetryAfter, _time.GetUtcNow().UtcDateTime),
            },
            _ => SubscriptionError.Validation("Polar refused the request."),
        };
    }

    // Each call is bounded by PolarOptions.CallTimeout, so an outage answers ProviderUnavailable within seconds.
    private async Task<Result<T>> CallAsync<T>(string operation, Func<CancellationToken, Task<Result<T>>> call, CancellationToken ct)
    {
        var options = Options;
        if (string.IsNullOrWhiteSpace(options.AccessToken))
        {
            LogNoToken(_logger, operation);
            return Result.Failure<T>(SubscriptionError.ProviderSetup("Polar is not configured: set PolarOptions.AccessToken."));
        }

        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(ct);
        bounded.CancelAfter(options.CallTimeout > TimeSpan.Zero ? options.CallTimeout : TimeSpan.FromSeconds(10));
        try
        {
            return await call(bounded.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            // A refused connection, a timeout, or this call's bound: Polar is down for now.
            LogUnreachable(_logger, ex, operation);
            return Result.Failure<T>(SubscriptionError.ProviderUnavailable("Polar could not be reached; try again later."));
        }
    }

    // Polar announces a retiring API version with Deprecation or Sunset headers: reported once per process.
    private void ReportDeprecation(HttpResponseMessage response, string apiVersion)
    {
        var deprecation = First(response, "Deprecation");
        var sunset = First(response, "Sunset");
        if ((deprecation is not null || sunset is not null) && Interlocked.Exchange(ref _deprecationReported, 1) == 0)
        {
            LogDeprecated(_logger, apiVersion, deprecation ?? "no date", sunset ?? "not announced");
        }
    }

    private static string? First(HttpResponseMessage response, string header) =>
        response.Headers.TryGetValues(header, out var values) ? values.FirstOrDefault() : null;

    [LoggerMessage(Level = LogLevel.Error, Message = "A Polar webhook arrived but PolarOptions.WebhookSecret is not set; refused.")]
    private static partial void LogNoWebhookSecret(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Polar {Operation} skipped: PolarOptions.AccessToken is not set.")]
    private static partial void LogNoToken(ILogger logger, string operation);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Polar answered the {Operation} call with {Status}.")]
    private static partial void LogRefused(ILogger logger, string operation, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Polar answered the {Operation} call with a body that could not be read.")]
    private static partial void LogUnreadable(ILogger logger, string operation);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Polar could not be reached for the {Operation} call.")]
    private static partial void LogUnreachable(ILogger logger, Exception exception, string operation);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Polar API version {ApiVersion} is deprecated ({Deprecation}); sunset {Sunset}. Move PolarOptions.ApiVersion after checking Polar's changelog.")]
    private static partial void LogDeprecated(ILogger logger, string apiVersion, string deprecation, string sunset);

    private readonly record struct PolarResponse(HttpStatusCode Status, string Body, string? RetryAfter);
}
