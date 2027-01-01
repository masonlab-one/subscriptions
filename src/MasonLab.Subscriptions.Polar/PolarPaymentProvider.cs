using Polly;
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
using MasonLab.Subscriptions.SharedKernel.Enums;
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
/// A POST or PATCH is never retried: Polar takes no idempotency key, so a retried checkout, change or refund could
/// happen twice, and the requests' <c>IdempotencyKey</c> is not sent.
/// <see cref="PolarResilience"/> retries reads once and answers a 429 at once with the time to call again.
/// </remarks>
public sealed partial class PolarPaymentProvider
    : IPaymentCheckout, IPaymentProducts, IPaymentEventReceiver, IPaymentSubscriptionControl, IPaymentPlanChange, IPaymentRefunds, IPaymentCustomerSubscriptions,
      IPaymentSubscriptionDiscounts, IPaymentSubscriptionEnding
{
    /// <summary>The header carrying <see cref="PolarOptions.ApiVersion"/>.</summary>
    public const string VersionHeader = "Polar-Version";

    // A subscriber holds a handful of subscriptions; the page cap only bounds a runaway answer.
    private const int ListPageSize = 100;
    private const int MaxListPages = 10;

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
        if (SeatsRefusal(request) is { } invalid)
        {
            return Task.FromResult(Result.Failure<PaymentCheckout>(invalid));
        }

        var metadata = Stamp(request.SubscriberId);
        metadata[PolarMetadata.PriceId] = request.PriceId.ToString();
        metadata[PolarMetadata.SubscriptionId] = request.SubscriptionId.ToString();
        var body = CheckoutBody(request.SubscriberId, request.ProviderPriceId, request.Currency, request.CustomerName, request.CustomerEmail, request.ReturnUrl, metadata);
        if (request.ProviderDiscountId is { Length: > 0 } discount)
        {
            body["discount_id"] = discount;
        }

        if (request.Quantity is { } seats)
        {
            // Polar sells per-unit prices as seat-based products.
            body["seats"] = seats;
        }

        if (request.MinQuantity is { } fewest)
        {
            body["min_seats"] = fewest;
        }

        if (request.MaxQuantity is { } most)
        {
            body["max_seats"] = most;
        }

        return CheckoutAsync("checkout", request.SubscriberId, request.CustomerName, body, cancellationToken, startsSubscription: true);
    }

    // Polar takes 1 to 10,000 seats; the bounds must hold the seats asked for.
    private static SubscriptionError? SeatsRefusal(PaymentCheckoutRequest request)
    {
        if (request.Quantity is < 1 || request.MinQuantity is < 1 || request.MaxQuantity is < 1)
        {
            return SubscriptionError.Validation("A checkout is for at least one seat.", nameof(request.Quantity));
        }

        if (request.MinQuantity > request.MaxQuantity)
        {
            return SubscriptionError.Validation("The fewest seats are more than the most seats.", nameof(request.MinQuantity));
        }

        return request.Quantity < request.MinQuantity || request.Quantity > request.MaxQuantity
            ? SubscriptionError.Validation("The seats are outside the fewest and most the buyer may choose.", nameof(request.Quantity))
            : null;
    }

    /// <inheritdoc />
    /// <remarks>Polar applies the change from the next billing cycle.</remarks>
    public Task<Result<ProviderSubscriptionState>> SetSubscriptionDiscountAsync(
        string providerSubscriptionId, string? providerDiscountId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerSubscriptionId);
        if (providerDiscountId is not null && string.IsNullOrWhiteSpace(providerDiscountId))
        {
            return Task.FromResult(Result.Failure<ProviderSubscriptionState>(
                SubscriptionError.Validation("A discount id is not blank; pass null to remove the discount.", nameof(providerDiscountId))));
        }

        return CallAsync("discount change", async ct =>
        {
            var body = new JsonObject { ["discount_id"] = providerDiscountId };
            var response = await SendAsync(HttpMethod.Patch, "v1/subscriptions/" + Uri.EscapeDataString(providerSubscriptionId), body, ct).ConfigureAwait(false);
            return Read(response, "discount change", PolarSubscriptionMapper.Map);
        }, cancellationToken);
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
                    "Polar refused to read the product; the access token needs the products:read scope.") with
                { ProviderStatusCode = (int)response.Status });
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
    /// <remarks>Polar finds the customer by external id, which every checkout sets to the subscriber id.</remarks>
    public Task<Result<IReadOnlyList<ProviderSubscriptionState>>> ListCustomerSubscriptionsAsync(string subscriberId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriberId);
        return CallAsync<IReadOnlyList<ProviderSubscriptionState>>("customer subscriptions", async ct =>
        {
            var found = new List<ProviderSubscriptionState>();
            for (var page = 1; page <= MaxListPages; page++)
            {
                var path = string.Create(
                    CultureInfo.InvariantCulture,
                    $"v1/subscriptions/?external_customer_id={Uri.EscapeDataString(subscriberId)}&limit={ListPageSize}&page={page}");
                var response = await SendAsync(HttpMethod.Get, path, null, ct).ConfigureAwait(false);
                var read = Read(response, "customer subscriptions", PageOf);
                if (!read.IsSuccess)
                {
                    return Result.Failure<IReadOnlyList<ProviderSubscriptionState>>(read.Error!);
                }

                found.AddRange(read.Value!.Items);
                if (page >= read.Value.MaxPage)
                {
                    break;
                }
            }

            return Result.Success<IReadOnlyList<ProviderSubscriptionState>>(found);
        }, cancellationToken);
    }

    // One page of a list answer: its readable subscriptions and how many pages there are.
    private static SubscriptionPage? PageOf(JsonElement body)
    {
        if (!body.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var maxPage = body.TryGetProperty("pagination", out var pagination) && pagination.TryGetProperty("max_page", out var max)
            && max.TryGetInt64(out var pages) ? pages : 1;
        return new SubscriptionPage(items.EnumerateArray().Select(PolarSubscriptionMapper.Map).OfType<ProviderSubscriptionState>().ToList(), maxPage);
    }

    private sealed record SubscriptionPage(List<ProviderSubscriptionState> Items, long MaxPage);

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
    /// <remarks>Polar can end every subscription it sells, so this is true without a call to Polar.</remarks>
    public Task<Result<bool>> CanEndAsync(string providerSubscriptionId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerSubscriptionId);
        return Task.FromResult(Result.Success(true));
    }

    /// <inheritdoc />
    /// <remarks>
    /// Polar revokes the subscription at once, also while a payment is being retried or a cancellation is set for the
    /// period end. It needs only the <c>subscriptions:write</c> scope. On an active subscription with a usage-based
    /// price, Polar bills the usage so far.
    /// </remarks>
    public Task<Result<ProviderSubscriptionEnd>> EndAsync(string providerSubscriptionId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerSubscriptionId);
        var path = "v1/subscriptions/" + Uri.EscapeDataString(providerSubscriptionId);
        return CallAsync("subscription end", async ct =>
        {
            var revoked = await SendAsync(HttpMethod.Patch, path, new JsonObject { ["revoke"] = true }, ct).ConfigureAwait(false);
            if (!MayHaveEnded(revoked.Status))
            {
                return Read(revoked, "subscription end", EndOf);
            }

            // Polar answers 403 both for a missing scope and for a subscription that has already ended, so only the
            // subscription itself tells the two apart.
            var current = Read(
                await SendAsync(HttpMethod.Get, path, null, ct).ConfigureAwait(false),
                "subscription end",
                body => PolarSubscriptionMapper.Map(body) is null ? null : new EndReading(EndOf(body)));
            if (!current.IsSuccess)
            {
                return Result.Failure<ProviderSubscriptionEnd>(current.Error!);
            }

            return current.Value!.End is { } ended
                ? Result.Success(ended)
                : Result.Failure<ProviderSubscriptionEnd>(EndRefusal(revoked));
        }, cancellationToken);
    }

    // A refusal a subscription that has already ended could have caused. The others say what is wrong by themselves: the
    // token (401), the id (404), the request (422), or an outage or throttling (408, 429, 5xx).
    private static bool MayHaveEnded(HttpStatusCode status) =>
        (int)status is >= 400 and < 500
        && status is not (HttpStatusCode.Unauthorized or HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity
            or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests);

    private static ProviderSubscriptionEnd? EndOf(JsonElement body) =>
        PolarSubscriptionMapper.EndedAt(body) is { } at ? new ProviderSubscriptionEnd(at) : null;

    // Still running after a refusal. Polar names the refusals that are about the subscription; any other 403 is the token's.
    private SubscriptionError EndRefusal(PolarResponse refused) =>
        refused.Status == HttpStatusCode.Forbidden && PolarRefusal.IsAboutTheSubscription(refused.Body)
            ? SubscriptionError.Conflict("Polar refused to end the subscription, and it is still running.") with { ProviderStatusCode = (int)refused.Status }
            : ErrorFor("subscription end", refused)!;

    private sealed record EndReading(ProviderSubscriptionEnd? End);

    /// <inheritdoc />
    /// <remarks>
    /// Polar changes the product and the seats in separate calls, so a change of both is two calls: the product first,
    /// then the seats. If the second is refused the first stands, and your subscription follows Polar's next report.
    /// </remarks>
    public Task<Result<ProviderChangeResult>> ChangeSubscriptionAsync(ProviderSubscriptionChange request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ProviderSubscriptionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ProviderPriceId);
        if (request.Quantity is < 1)
        {
            return Task.FromResult(Result.Failure<ProviderChangeResult>(
                SubscriptionError.Validation("A subscription holds at least one seat.", nameof(request.Quantity))));
        }

        var path = "v1/subscriptions/" + Uri.EscapeDataString(request.ProviderSubscriptionId);
        var proration = ProrationOf(request.Proration);
        return CallAsync("plan change", async ct =>
        {
            var read = Read(await SendAsync(HttpMethod.Get, path, null, ct).ConfigureAwait(false), "plan change", PolarSubscriptionMapper.Map);
            if (!read.IsSuccess)
            {
                return Result.Failure<ProviderChangeResult>(read.Error!);
            }

            var state = read.Value!;
            if (!string.Equals(state.ProductId, request.ProviderPriceId, StringComparison.Ordinal))
            {
                var body = new JsonObject { ["product_id"] = request.ProviderPriceId, ["proration_behavior"] = proration };
                read = Read(await SendAsync(HttpMethod.Patch, path, body, ct).ConfigureAwait(false), "plan change", PolarSubscriptionMapper.Map);
                if (!read.IsSuccess)
                {
                    return Result.Failure<ProviderChangeResult>(read.Error!);
                }
            }

            if (request.Quantity is { } seats && seats != (read.Value!.PendingChange?.Quantity ?? read.Value.Quantity))
            {
                var body = new JsonObject { ["seats"] = seats, ["proration_behavior"] = proration };
                read = Read(await SendAsync(HttpMethod.Patch, path, body, ct).ConfigureAwait(false), "seat change", PolarSubscriptionMapper.Map);
                if (!read.IsSuccess)
                {
                    return Result.Failure<ProviderChangeResult>(read.Error!);
                }
            }

            return Result.Success(read.Value!.PendingChange is { } pending
                ? new ProviderChangeResult(ProviderChangeStatus.Scheduled) { EffectiveAt = pending.At }
                : new ProviderChangeResult(ProviderChangeStatus.Applied));
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<SubscriptionError?> CancelPendingChangeAsync(string providerSubscriptionId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerSubscriptionId);
        var result = await CallAsync("pending change withdrawal", async ct =>
        {
            var body = new JsonObject { ["pending_update"] = null };
            var response = await SendAsync(HttpMethod.Patch, "v1/subscriptions/" + Uri.EscapeDataString(providerSubscriptionId), body, ct).ConfigureAwait(false);
            return Read(response, "pending change withdrawal", PolarSubscriptionMapper.Map);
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
                return Result.Failure<ProviderRefund>(SubscriptionError.Conflict("Polar has already refunded this order.") with { ProviderStatusCode = (int)response.Status });
            }

            return Read(response, "refund", refund => PolarJson.Text(refund, "id") is { Length: > 0 } id
                ? new ProviderRefund(id, PolarEventMapper.RefundStatusOf(PolarJson.Text(refund, "status")))
                : null);
        }, cancellationToken);
    }

    private static string ProrationOf(ProviderProration proration) => proration switch
    {
        ProviderProration.ChargeNow => "invoice",
        ProviderProration.NextInvoice => "prorate",
        ProviderProration.NextPeriod => "next_period",
        _ => throw new ArgumentOutOfRangeException(nameof(proration), proration, "Unknown proration."),
    };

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

    private Task<Result<PaymentCheckout>> CheckoutAsync(
        string operation, string subscriberId, string customerName, JsonObject body, CancellationToken cancellationToken, bool startsSubscription = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriberId);
        return CallAsync(operation, async ct =>
        {
            if (startsSubscription && Options.CheckMultipleSubscriptions && await SecondSubscriptionRefusalAsync(subscriberId, ct).ConfigureAwait(false) is { } second)
            {
                return Result.Failure<PaymentCheckout>(second);
            }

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

    // A subscriber who holds a billable subscription (trialing, active or past due) may start another only where the
    // organization allows several: the same statuses Polar's own checkout counts.
    private async Task<SubscriptionError?> SecondSubscriptionRefusalAsync(string subscriberId, CancellationToken ct)
    {
        var held = await ListCustomerSubscriptionsAsync(subscriberId, ct).ConfigureAwait(false);
        if (!held.IsSuccess)
        {
            return held.Error;
        }

        if (!held.Value!.Any(subscription => !subscription.Ended && subscription.Status is ProviderStatus.Trialing or ProviderStatus.Active or ProviderStatus.PastDue))
        {
            return null;
        }

        var response = await SendAsync(HttpMethod.Get, "v1/organizations/?limit=1", null, ct).ConfigureAwait(false);
        if (response.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return SubscriptionError.ProviderSetup(
                "Polar refused to read the organization; CheckMultipleSubscriptions needs the organizations:read scope.") with
            { ProviderStatusCode = (int)response.Status };
        }

        var allowed = Read(response, "organization read", AllowsMultipleSubscriptions);
        if (!allowed.IsSuccess)
        {
            return allowed.Error;
        }

        // A setting of your Polar organization, not a clash in this request: ProviderSetup keeps it apart from the
        // Conflict a refused field (422) answers.
        return allowed.Value!.Value ? null : SubscriptionError.ProviderSetup(
            "This subscriber already has a Polar subscription, and the Polar organization allows one per customer: change "
            + "that subscription's plan, or turn on \"Allow multiple subscriptions\" in Polar's settings.");
    }

    // The organization an access token belongs to is the only one it lists.
    private static bool? AllowsMultipleSubscriptions(JsonElement body) =>
        body.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0
            && items[0].TryGetProperty("subscription_settings", out var settings)
            && settings.TryGetProperty("allow_multiple_subscriptions", out var allow)
            && allow.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? allow.GetBoolean()
            : null;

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

    private SubscriptionError? ErrorFor(string operation, PolarResponse response) =>
        (int)response.Status is >= 200 and < 300 ? null : RefusalFor(operation, response) with { ProviderStatusCode = (int)response.Status };

    private SubscriptionError RefusalFor(string operation, PolarResponse response)
    {
        var status = (int)response.Status;

        if (response.Status == HttpStatusCode.UnprocessableEntity)
        {
            var refusal = PolarRefusal.ErrorFor(response.Body);
            LogRefusedFields(_logger, operation, refusal.Message);
            return refusal;
        }

        LogRefused(_logger, operation, status);
        return response.Status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                SubscriptionError.ProviderSetup("Polar refused the access token; check the token and its scopes."),
            HttpStatusCode.NotFound => SubscriptionError.NotFound("Polar has no such object."),
            HttpStatusCode.PaymentRequired =>
                SubscriptionError.Conflict("Polar could not take the payment for this change (declined, or the bank asked the subscriber to confirm); nothing changed."),
            HttpStatusCode.Conflict => SubscriptionError.Conflict("Polar holds a pending change for this subscription; withdraw it first."),
            HttpStatusCode.TooManyRequests => SubscriptionError.ProviderUnavailable("Polar is throttling calls; try again later.") with
            {
                RetryAt = ProviderRetryAfter.Until(response.RetryAfter, _time.GetUtcNow().UtcDateTime),
            },
            HttpStatusCode.RequestTimeout => SubscriptionError.ProviderUnavailable("Polar did not answer in time; try again later."),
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
        catch (Exception ex) when (ex is HttpRequestException or ExecutionRejectedException
            || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            // A refused connection, a timeout, this call's bound, or the resilience pipeline refusing the call (an
            // attempt or total timeout, an open circuit, the concurrency limit): Polar is down for now.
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Polar refused the {Operation} call (422): {Reason}")]
    private static partial void LogRefusedFields(ILogger logger, string operation, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Polar answered the {Operation} call with a body that could not be read.")]
    private static partial void LogUnreadable(ILogger logger, string operation);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Polar could not be reached for the {Operation} call.")]
    private static partial void LogUnreachable(ILogger logger, Exception exception, string operation);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Polar API version {ApiVersion} is deprecated ({Deprecation}); sunset {Sunset}. Move PolarOptions.ApiVersion after checking Polar's changelog.")]
    private static partial void LogDeprecated(ILogger logger, string apiVersion, string deprecation, string sunset);

    private readonly record struct PolarResponse(HttpStatusCode Status, string Body, string? RetryAfter);
}
