using Polly;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Application.Providers.Services;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using static MasonLab.Subscriptions.Stripe.StripeJson;

namespace MasonLab.Subscriptions.Stripe;

/// <summary>
/// Stripe as a payment provider. Checkout stamps the subscriber, price and subscription (or purchase) as metadata on
/// the session and on the subscription or payment it creates, so each event finds its records. A subscription is
/// read as its first item: one price, with its quantity as the seats.
/// </summary>
/// <remarks>
/// Every POST carries an <c>Idempotency-Key</c> (the request's <c>IdempotencyKey</c>, or one made per call), so
/// <see cref="StripeResilience"/> can retry it. Stripe is not a merchant of record: tax registration and filing stay
/// yours (see <see cref="StripeOptions.AutomaticTax"/>).
/// </remarks>
public sealed partial class StripePaymentProvider
    : IPaymentCheckout, IPaymentProducts, IPaymentEventReceiver, IPaymentEventResolver, IPaymentSubscriptionControl, IPaymentPlanChange, IPaymentRefunds,
        IPaymentCustomerSubscriptions
{
    /// <summary>The header carrying <see cref="StripeOptions.ApiVersion"/>.</summary>
    public const string VersionHeader = "Stripe-Version";

    /// <summary>The header carrying a POST's idempotency key.</summary>
    public const string IdempotencyHeader = "Idempotency-Key";

    private readonly HttpClient _http;
    private readonly IOptionsMonitor<StripeOptions> _options;
    private readonly TimeProvider _time;
    private readonly ILogger<StripePaymentProvider> _logger;

    /// <summary>Creates the provider over a typed <see cref="HttpClient"/>.</summary>
    /// <param name="http">The HTTP client (register with <see cref="Microsoft.Extensions.DependencyInjection.StripeServiceCollectionExtensions.AddStripePayments"/>).</param>
    /// <param name="options">The settings, read on every call so rolled secrets apply at once.</param>
    /// <param name="time">The clock, for webhook timestamps and when a subscription was read.</param>
    /// <param name="logger">The logger.</param>
    public StripePaymentProvider(HttpClient http, IOptionsMonitor<StripeOptions> options, TimeProvider time, ILogger<StripePaymentProvider> logger)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public string Name => StripeOptions.ProviderName;

    private StripeOptions Options => _options.CurrentValue;

    /// <inheritdoc />
    public Task<Result<PaymentCheckout>> CreateCheckoutAsync(PaymentCheckoutRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SubscriberId);
        if (request.Quantity is < 1 || request.MinQuantity is < 1 || request.MaxQuantity is < 1)
        {
            return Task.FromResult(Result.Failure<PaymentCheckout>(SubscriptionError.Validation("A checkout is for at least one unit.", nameof(request.Quantity))));
        }

        if (request.MinQuantity > request.MaxQuantity || (request.Quantity ?? 1) < request.MinQuantity || (request.Quantity ?? 1) > request.MaxQuantity)
        {
            return Task.FromResult(Result.Failure<PaymentCheckout>(
                SubscriptionError.Validation("The units are outside the fewest and most the buyer may choose.", nameof(request.Quantity))));
        }

        var metadata = Stamp(request.SubscriberId);
        metadata[StripeMetadata.PriceId] = request.PriceId.ToString();
        metadata[StripeMetadata.SubscriptionId] = request.SubscriptionId.ToString();
        var form = CheckoutForm("subscription", request.SubscriberId, request.ProviderPriceId, request.Quantity ?? 1, request.Currency, request.CustomerEmail, request.ReturnUrl, metadata)
            .Metadata("subscription_data[metadata]", metadata);
        if (request.ProviderDiscountId is { Length: > 0 } discount)
        {
            form.Add(discount.StartsWith("promo_", StringComparison.Ordinal) ? "discounts[0][promotion_code]" : "discounts[0][coupon]", discount);
        }

        if (request.MinQuantity is not null || request.MaxQuantity is not null)
        {
            // Stripe lets the buyer change the quantity on the checkout page, from 0 to 99 unless bounded.
            form.Add("line_items[0][adjustable_quantity][enabled]", "true")
                .Add("line_items[0][adjustable_quantity][minimum]", request.MinQuantity ?? 1);
            if (request.MaxQuantity is { } most)
            {
                form.Add("line_items[0][adjustable_quantity][maximum]", most);
            }
        }

        return CheckoutAsync("checkout", form, request.IdempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<PaymentCheckout>> CreateOneOffCheckoutAsync(OneOffCheckoutRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SubscriberId);
        var metadata = Stamp(request.SubscriberId);
        metadata[StripeMetadata.PriceId] = request.PriceId.ToString();
        metadata[StripeMetadata.PurchaseId] = request.PurchaseId.ToString();
        var form = CheckoutForm("payment", request.SubscriberId, request.ProviderPriceId, 1, request.Currency, request.CustomerEmail, request.ReturnUrl, metadata)
            .Metadata("payment_intent_data[metadata]", metadata);
        return CheckoutAsync("one-off checkout", form, request.IdempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<ProviderProduct>> GetProductAsync(string providerPriceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerPriceId);
        return CallAsync("price read", async ct =>
        {
            var path = "v1/prices/" + Uri.EscapeDataString(providerPriceId) + "?expand[]=product&expand[]=currency_options";
            var response = await SendAsync(HttpMethod.Get, path, null, null, ct).ConfigureAwait(false);
            return Read(response, "price read", StripeProductMapper.Map);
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

        var tolerance = options.WebhookTolerance > TimeSpan.Zero ? options.WebhookTolerance : TimeSpan.FromSeconds(1);
        string?[] secrets = [options.WebhookSecret, options.PreviousWebhookSecret];
        if (StripeWebhookVerifier.Verify(secrets.OfType<string>(), tolerance, delivery.Headers, delivery.Body.Span, _time.GetUtcNow()) is { } refused)
        {
            return Result.Failure<PaymentWebhookEnvelope>(refused);
        }

        var payload = Encoding.UTF8.GetString(delivery.Body.Span);
        JsonElement root;
        try
        {
            root = Parse(payload);
        }
        catch (JsonException)
        {
            return Result.Failure<PaymentWebhookEnvelope>(SubscriptionError.Validation("The webhook body is not a Stripe event."));
        }

        return Text(root, "id") is { Length: > 0 } id && StripeEventMapper.TypeOf(payload) is { } type
            ? Result.Success(new PaymentWebhookEnvelope(id, type, payload))
            : Result.Failure<PaymentWebhookEnvelope>(SubscriptionError.Validation("The webhook body is not a Stripe event."));
    }

    /// <inheritdoc />
    public Result<PaymentEventFacts> MapEvent(PaymentWebhookEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return StripeEventMapper.Map(envelope.EventType, envelope.Payload);
    }

    /// <inheritdoc />
    /// <remarks>
    /// A refund or dispute names the payment (a PaymentIntent); one that paid a subscription invoice is reported against
    /// that invoice, the order id its payment was recorded under. A one-off payment keeps the PaymentIntent.
    /// </remarks>
    public async Task<Result<PaymentEventFacts>> ResolveAsync(
        PaymentWebhookEnvelope envelope, PaymentEventFacts facts, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(facts);
        var payment = facts.Refund?.OrderId ?? facts.Dispute?.OrderId;
        if (payment is null || !payment.StartsWith("pi_", StringComparison.Ordinal))
        {
            return Result.Success(facts);
        }

        var invoice = await InvoiceOfAsync(payment, cancellationToken).ConfigureAwait(false);
        if (!invoice.IsSuccess)
        {
            return Result.Failure<PaymentEventFacts>(invoice.Error!);
        }

        if (invoice.Value is not { } invoiceId)
        {
            return Result.Success(facts);
        }

        return Result.Success(facts with
        {
            Refund = facts.Refund is { } refund ? refund with { OrderId = invoiceId } : null,
            Dispute = facts.Dispute is { } dispute ? dispute with { OrderId = invoiceId } : null,
        });
    }

    /// <inheritdoc />
    public Task<Result<ProviderSubscriptionState>> GetSubscriptionAsync(string providerSubscriptionId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerSubscriptionId);
        return CallAsync("subscription read", async ct =>
        {
            var response = await SendAsync(HttpMethod.Get, SubscriptionPath(providerSubscriptionId), null, null, ct).ConfigureAwait(false);
            return ReadSubscription(response, "subscription read");
        }, cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Stripe searches subscriptions by the <c>subscriber_id</c> metadata every checkout stamps. Stripe's search lags
    /// writes by up to about a minute, which suits a reconciliation that looks for payments whose webhooks were lost.
    /// </remarks>
    public Task<Result<IReadOnlyList<ProviderSubscriptionState>>> ListCustomerSubscriptionsAsync(string subscriberId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriberId);
        var query = Uri.EscapeDataString($"metadata['{StripeMetadata.SubscriberId}']:'{subscriberId.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal)}'");
        return CallAsync<IReadOnlyList<ProviderSubscriptionState>>("customer subscriptions", async ct =>
        {
            var found = new List<ProviderSubscriptionState>();
            string? next = null;
            for (var page = 0; page < MaxListPages; page++)
            {
                var path = $"v1/subscriptions/search?query={query}&limit={ListPageSize}" + (next is null ? string.Empty : "&page=" + Uri.EscapeDataString(next));
                var response = await SendAsync(HttpMethod.Get, path, null, null, ct).ConfigureAwait(false);
                var read = Read(response, "customer subscriptions", body => SearchPageOf(body, _time.GetUtcNow().UtcDateTime));
                if (!read.IsSuccess)
                {
                    return Result.Failure<IReadOnlyList<ProviderSubscriptionState>>(read.Error!);
                }

                found.AddRange(read.Value!.Items);
                next = read.Value.Next;
                if (next is null)
                {
                    break;
                }
            }

            return Result.Success<IReadOnlyList<ProviderSubscriptionState>>(found);
        }, cancellationToken);
    }

    private static SubscriptionPage? SearchPageOf(JsonElement body, DateTime observedAt)
    {
        if (!body.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var next = Flag(body, "has_more") ? Text(body, "next_page") : null;
        return new SubscriptionPage(
            data.EnumerateArray().Select(s => StripeSubscriptionMapper.Map(s, observedAt)).OfType<ProviderSubscriptionState>().ToList(), next);
    }

    private sealed record SubscriptionPage(List<ProviderSubscriptionState> Items, string? Next);

    /// <inheritdoc />
    /// <remarks>Stripe opens the portal by customer, so the request needs <see cref="PaymentPortalRequest.ProviderCustomerId"/>.</remarks>
    public Task<Result<Uri>> GetPortalLinkAsync(PaymentPortalRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ProviderCustomerId))
        {
            return Task.FromResult(Result.Failure<Uri>(SubscriptionError.Validation(
                "Stripe opens the portal by customer: pass the subscription's ProviderCustomerId.", nameof(request.ProviderCustomerId))));
        }

        return CallAsync("portal", async ct =>
        {
            var form = new StripeForm().Add("customer", request.ProviderCustomerId).Add("return_url", request.ReturnUrl.AbsoluteUri);
            var response = await SendAsync(HttpMethod.Post, "v1/billing_portal/sessions", form, null, ct).ConfigureAwait(false);
            return Read(response, "portal", session => UrlOf(session, "url"));
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<SubscriptionError?> SetCancelAtPeriodEndAsync(string providerSubscriptionId, bool cancel, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerSubscriptionId);
        var result = await CallAsync("cancel", async ct =>
        {
            var form = new StripeForm().Add("cancel_at_period_end", cancel);
            var response = await SendAsync(HttpMethod.Post, SubscriptionPath(providerSubscriptionId), form, null, ct).ConfigureAwait(false);
            return ReadSubscription(response, "cancel");
        }, cancellationToken).ConfigureAwait(false);
        return result.Error;
    }

    /// <inheritdoc />
    /// <remarks>
    /// <see cref="ProviderProration.ChargeNow"/> invoices the proration at once and holds the change until it is paid
    /// (<c>pending_if_incomplete</c>): a declined card or a bank's confirmation comes back as
    /// <see cref="ProviderChangeStatus.AwaitingPayment"/> with the invoice's payment page. <see cref="ProviderProration.NextPeriod"/>
    /// uses a subscription schedule whose second phase starts at the period end and is then released.
    /// </remarks>
    public Task<Result<ProviderChangeResult>> ChangeSubscriptionAsync(ProviderSubscriptionChange request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ProviderSubscriptionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ProviderPriceId);
        if (request.Quantity is < 1)
        {
            return Task.FromResult(Result.Failure<ProviderChangeResult>(
                SubscriptionError.Validation("A subscription holds at least one unit.", nameof(request.Quantity))));
        }

        return CallAsync("plan change", async ct =>
        {
            var current = await SendAsync(HttpMethod.Get, SubscriptionPath(request.ProviderSubscriptionId), null, null, ct).ConfigureAwait(false);
            var read = Read(current, "plan change", subscription => (JsonElement?)subscription);
            if (!read.IsSuccess)
            {
                return Result.Failure<ProviderChangeResult>(read.Error!);
            }

            var subscription = read.Value!.Value;
            var items = Items(subscription, "items").ToList();
            if (items.Count != 1 || Text(items[0], "id") is not { } itemId)
            {
                return Result.Failure<ProviderChangeResult>(SubscriptionError.Validation(
                    "Stripe subscriptions with more than one item are not changed by this package.", nameof(request.ProviderSubscriptionId)));
            }

            return request.Proration == ProviderProration.NextPeriod
                ? await ScheduleChangeAsync(request, subscription, items[0], ct).ConfigureAwait(false)
                : await ChangeNowAsync(request, itemId, ct).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>Voids the invoice a held change waits on, and releases a schedule this package set up for the renewal.</remarks>
    public async Task<SubscriptionError?> CancelPendingChangeAsync(string providerSubscriptionId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerSubscriptionId);
        var result = await CallAsync("pending change withdrawal", async ct =>
        {
            var current = await SendAsync(HttpMethod.Get, SubscriptionPath(providerSubscriptionId), null, null, ct).ConfigureAwait(false);
            var read = Read(current, "pending change withdrawal", subscription => (JsonElement?)subscription);
            if (!read.IsSuccess)
            {
                return Result.Failure<bool>(read.Error!);
            }

            var subscription = read.Value!.Value;
            if (Child(subscription, "pending_update") is not null && IdOf(subscription, "latest_invoice") is { } invoiceId)
            {
                var voided = await SendAsync(HttpMethod.Post, "v1/invoices/" + Uri.EscapeDataString(invoiceId) + "/void", new StripeForm(), null, ct)
                    .ConfigureAwait(false);
                if (ErrorFor("pending change withdrawal", voided) is { } refused)
                {
                    return Result.Failure<bool>(refused);
                }
            }

            if (IdOf(subscription, "schedule") is { } scheduleId)
            {
                var released = await SendAsync(HttpMethod.Post, "v1/subscription_schedules/" + Uri.EscapeDataString(scheduleId) + "/release", new StripeForm(), null, ct)
                    .ConfigureAwait(false);
                if (ErrorFor("pending change withdrawal", released) is { } refused)
                {
                    return Result.Failure<bool>(refused);
                }
            }

            return Result.Success(true);
        }, cancellationToken).ConfigureAwait(false);
        return result.Error;
    }

    /// <inheritdoc />
    /// <remarks>
    /// <see cref="ProviderRefundRequest.PaymentReference"/> is the order id the payment was recorded under: a
    /// subscription invoice (<c>in_…</c>), whose payment is looked up, or a one-off PaymentIntent (<c>pi_…</c>).
    /// </remarks>
    public Task<Result<ProviderRefund>> RefundAsync(ProviderRefundRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PaymentReference);
        if (request.Amount <= 0)
        {
            return Task.FromResult(Result.Failure<ProviderRefund>(SubscriptionError.Validation("A refund is for a positive amount.", nameof(request.Amount))));
        }

        return CallAsync("refund", async ct =>
        {
            var paymentIntent = request.PaymentReference;
            if (!paymentIntent.StartsWith("pi_", StringComparison.Ordinal))
            {
                var found = await PaymentOfAsync(request.PaymentReference, ct).ConfigureAwait(false);
                if (!found.IsSuccess)
                {
                    return Result.Failure<ProviderRefund>(found.Error!);
                }

                paymentIntent = found.Value!;
            }

            var form = new StripeForm()
                .Add("payment_intent", paymentIntent)
                .Add("amount", CurrencyMinorUnits.ToMinor(request.Amount, request.Currency))
                .Add("reason", "requested_by_customer")
                .Add($"metadata[{StripeMetadata.RefundReason}]", Truncate(request.Reason, 500));
            var response = await SendAsync(HttpMethod.Post, "v1/refunds", form, request.IdempotencyKey, ct).ConfigureAwait(false);
            return Read(response, "refund", refund => Text(refund, "id") is { Length: > 0 } id
                ? new ProviderRefund(id, StripeEventMapper.RefundStatusOf(Text(refund, "status")))
                : null);
        }, cancellationToken);
    }

    // A subscriber holds a handful of subscriptions; the page cap only bounds a runaway answer.
    private const int ListPageSize = 100;
    private const int MaxListPages = 10;

    private static string SubscriptionPath(string id) => "v1/subscriptions/" + Uri.EscapeDataString(id);

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];

    // The checkout's metadata, copied onto the subscription (or the PaymentIntent) it creates.
    private static Dictionary<string, string> Stamp(string subscriberId) => new(StringComparer.Ordinal) { [StripeMetadata.SubscriberId] = subscriberId };

    private static Uri? UrlOf(JsonElement body, string name) =>
        Text(body, name) is { Length: > 0 } url && Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri : null;

    private StripeForm CheckoutForm(
        string mode, string subscriberId, string providerPriceId, int quantity, string currency, string? customerEmail, Uri returnUrl, Dictionary<string, string> metadata)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerPriceId);
        ArgumentNullException.ThrowIfNull(returnUrl);
        var options = Options;
        var form = new StripeForm()
            .Add("mode", mode)
            .Add("line_items[0][price]", providerPriceId)
            .Add("line_items[0][quantity]", quantity)

            // Pinned to the price's currency, so a price with several currency options sells in yours.
            .Add("currency", currency.ToLowerInvariant())
            .Add("client_reference_id", subscriberId)
            .Add("success_url", returnUrl.AbsoluteUri)
            .Add("cancel_url", returnUrl.AbsoluteUri)
            .Metadata("metadata", metadata);
        if (!string.IsNullOrWhiteSpace(customerEmail))
        {
            form.Add("customer_email", customerEmail);
        }

        if (options.AutomaticTax)
        {
            form.Add("automatic_tax[enabled]", true);
        }

        if (options.BusinessCustomers)
        {
            form.Add("tax_id_collection[enabled]", true);
        }

        return form;
    }

    private Task<Result<PaymentCheckout>> CheckoutAsync(string operation, StripeForm form, string? idempotencyKey, CancellationToken cancellationToken) =>
        CallAsync(operation, async ct =>
        {
            var response = await SendAsync(HttpMethod.Post, "v1/checkout/sessions", form, idempotencyKey, ct).ConfigureAwait(false);
            return Read(response, operation, session => UrlOf(session, "url") is { } url ? new PaymentCheckout(url) : null);
        }, cancellationToken);

    private async Task<Result<ProviderChangeResult>> ChangeNowAsync(ProviderSubscriptionChange request, string itemId, CancellationToken ct)
    {
        var form = new StripeForm()
            .Add("items[0][id]", itemId)
            .Add("items[0][price]", request.ProviderPriceId)
            .Add("items[0][quantity]", request.Quantity)
            .Add("proration_behavior", request.Proration == ProviderProration.ChargeNow ? "always_invoice" : "create_prorations")
            .Add("expand[]", "latest_invoice");
        if (request.Proration == ProviderProration.ChargeNow)
        {
            form.Add("payment_behavior", "pending_if_incomplete");
        }

        var response = await SendAsync(HttpMethod.Post, SubscriptionPath(request.ProviderSubscriptionId), form, request.IdempotencyKey, ct).ConfigureAwait(false);
        return Read(response, "plan change", subscription =>
        {
            if (Child(subscription, "pending_update") is not { } pending)
            {
                return new ProviderChangeResult(ProviderChangeStatus.Applied);
            }

            var invoice = Child(subscription, "latest_invoice");
            return new ProviderChangeResult(ProviderChangeStatus.AwaitingPayment)
            {
                PaymentUrl = invoice is { } i ? UrlOf(i, "hosted_invoice_url") : null,
                EffectiveAt = Instant(pending, "expires_at"),
            };
        });
    }

    // The change waits for the renewal in a schedule: this period as it is, then the new price, then released.
    private async Task<Result<ProviderChangeResult>> ScheduleChangeAsync(
        ProviderSubscriptionChange request, JsonElement subscription, JsonElement item, CancellationToken ct)
    {
        if (Instant(item, "current_period_end") is not { } periodEnd || IdOf(item, "price") is not { } currentPrice)
        {
            return Result.Failure<ProviderChangeResult>(SubscriptionError.ProviderUnavailable("Stripe answered with a subscription this library cannot read."));
        }

        var target = await SendAsync(HttpMethod.Get, "v1/prices/" + Uri.EscapeDataString(request.ProviderPriceId), null, null, ct).ConfigureAwait(false);
        var recurring = Read(target, "plan change", price => Child(price, "recurring"));
        if (!recurring.IsSuccess)
        {
            return Result.Failure<ProviderChangeResult>(recurring.Error!);
        }

        string scheduleId;
        if (IdOf(subscription, "schedule") is { } existing)
        {
            scheduleId = existing;
        }
        else
        {
            var created = await SendAsync(
                HttpMethod.Post,
                "v1/subscription_schedules",
                new StripeForm().Add("from_subscription", Text(subscription, "id")),
                request.IdempotencyKey is null ? null : request.IdempotencyKey + "-schedule",
                ct).ConfigureAwait(false);
            var schedule = Read(created, "plan change", s => Text(s, "id"));
            if (!schedule.IsSuccess)
            {
                return Result.Failure<ProviderChangeResult>(schedule.Error!);
            }

            scheduleId = schedule.Value!;
        }

        var start = Instant(item, "current_period_start") ?? periodEnd;
        var currentQuantity = Number(item, "quantity");
        var form = new StripeForm()
            .Add("end_behavior", "release")
            .Add("proration_behavior", "none")
            .Add("phases[0][items][0][price]", currentPrice)
            .Add("phases[0][items][0][quantity]", currentQuantity)
            .Add("phases[0][start_date]", new DateTimeOffset(start).ToUnixTimeSeconds())
            .Add("phases[0][end_date]", new DateTimeOffset(periodEnd).ToUnixTimeSeconds())
            .Add("phases[1][items][0][price]", request.ProviderPriceId)
            .Add("phases[1][items][0][quantity]", request.Quantity ?? currentQuantity)
            .Add("phases[1][duration][interval]", Text(recurring.Value!.Value, "interval"))
            .Add("phases[1][duration][interval_count]", Number(recurring.Value.Value, "interval_count") ?? 1);
        var updated = await SendAsync(HttpMethod.Post, "v1/subscription_schedules/" + Uri.EscapeDataString(scheduleId), form, request.IdempotencyKey, ct)
            .ConfigureAwait(false);
        return Read(updated, "plan change", _ => new ProviderChangeResult(ProviderChangeStatus.Scheduled) { EffectiveAt = periodEnd });
    }

    // The invoice a PaymentIntent paid, or null when it paid none (a one-off payment).
    private Task<Result<string?>> InvoiceOfAsync(string paymentIntent, CancellationToken cancellationToken) =>
        CallAsync("invoice lookup", async ct =>
        {
            var path = "v1/invoice_payments?limit=1&payment[type]=payment_intent&payment[payment_intent]=" + Uri.EscapeDataString(paymentIntent);
            var response = await SendAsync(HttpMethod.Get, path, null, null, ct).ConfigureAwait(false);
            if (ErrorFor("invoice lookup", response) is { } refused)
            {
                return Result.Failure<string?>(refused);
            }

            try
            {
                var first = Items(Parse(response.Body), "data").FirstOrDefault();
                return Result.Success(first.ValueKind == JsonValueKind.Object ? IdOf(first, "invoice") : null);
            }
            catch (JsonException)
            {
                return Result.Failure<string?>(Unreadable("invoice lookup"));
            }
        }, cancellationToken);

    // The PaymentIntent that paid an invoice.
    private async Task<Result<string>> PaymentOfAsync(string invoiceId, CancellationToken ct)
    {
        var response = await SendAsync(HttpMethod.Get, "v1/invoices/" + Uri.EscapeDataString(invoiceId) + "?expand[]=payments", null, null, ct).ConfigureAwait(false);
        var invoice = Read(response, "refund", body => (JsonElement?)body);
        if (!invoice.IsSuccess)
        {
            return Result.Failure<string>(invoice.Error!);
        }

        var paymentIntent = Items(invoice.Value!.Value, "payments")
            .Where(p => Text(p, "status") is null or "paid")
            .Select(p => Child(p, "payment") is { } payment ? IdOf(payment, "payment_intent") : null)
            .FirstOrDefault(id => id is not null);
        return paymentIntent is null
            ? Result.Failure<string>(SubscriptionError.NotFound($"Stripe invoice {invoiceId} has no payment to refund."))
            : Result.Success(paymentIntent);
    }

    private Result<ProviderSubscriptionState> ReadSubscription(StripeResponse response, string operation) =>
        Read(response, operation, subscription => StripeSubscriptionMapper.Map(subscription, _time.GetUtcNow().UtcDateTime));

    private async Task<StripeResponse> SendAsync(HttpMethod method, string path, StripeForm? form, string? idempotencyKey, CancellationToken ct)
    {
        var options = Options;
        using var request = new HttpRequestMessage(method, new Uri(options.ResolveBaseAddress(), path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.SecretKey);
        request.Headers.TryAddWithoutValidation(VersionHeader, string.IsNullOrWhiteSpace(options.ApiVersion) ? StripeOptions.DefaultApiVersion : options.ApiVersion);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (form is not null)
        {
            request.Content = form.ToContent();
        }

        if (method == HttpMethod.Post)
        {
            // Set once per call, so the resilience pipeline's retries reuse it and Stripe runs the request once.
            request.Headers.TryAddWithoutValidation(IdempotencyHeader, string.IsNullOrWhiteSpace(idempotencyKey) ? Guid.NewGuid().ToString() : idempotencyKey);
        }

        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var retryAfter = response.Headers.TryGetValues(ProviderRetryAfter.Header, out var values) ? values.FirstOrDefault() : null;
        return new StripeResponse(response.StatusCode, text, retryAfter);
    }

    // A success body read by the mapper; a refusal answered as the caller's to fix, an outage as unavailable.
    private Result<T> Read<T>(StripeResponse response, string operation, Func<JsonElement, T?> map)
    {
        if (ErrorFor(operation, response) is { } error)
        {
            return Result.Failure<T>(error);
        }

        try
        {
            if (map(Parse(string.IsNullOrEmpty(response.Body) ? "{}" : response.Body)) is { } value)
            {
                return Result.Success(value);
            }
        }
        catch (JsonException)
        {
            // Falls through: a 2xx answer that is not the expected body.
        }

        return Result.Failure<T>(Unreadable(operation));
    }

    private SubscriptionError Unreadable(string operation)
    {
        LogUnreadable(_logger, operation);
        return SubscriptionError.ProviderUnavailable("Stripe answered with a body this library cannot read.");
    }

    private SubscriptionError? ErrorFor(string operation, StripeResponse response)
    {
        var status = (int)response.Status;
        if (status is >= 200 and < 300)
        {
            return null;
        }

        LogRefused(_logger, operation, status);
        var now = _time.GetUtcNow().UtcDateTime;
        return response.Status switch
        {
            HttpStatusCode.Unauthorized => SubscriptionError.ProviderSetup("Stripe refused the secret key; check StripeOptions.SecretKey."),
            HttpStatusCode.Forbidden => SubscriptionError.ProviderSetup("Stripe refused the call; a restricted key needs permission for it."),
            HttpStatusCode.TooManyRequests => SubscriptionError.ProviderUnavailable("Stripe is throttling calls; try again later.") with
            {
                RetryAt = ProviderRetryAfter.Until(response.RetryAfter, now),
            },
            _ when status >= 500 => SubscriptionError.ProviderUnavailable("Stripe is unavailable; try again later.") with
            {
                RetryAt = response.RetryAfter is null ? null : ProviderRetryAfter.Until(response.RetryAfter, now),
            },
            _ => StripeRefusal.ErrorFor(response.Status, response.Body),
        };
    }

    // Each call is bounded by StripeOptions.CallTimeout, so an outage answers ProviderUnavailable within seconds.
    private async Task<Result<T>> CallAsync<T>(string operation, Func<CancellationToken, Task<Result<T>>> call, CancellationToken ct)
    {
        var options = Options;
        if (string.IsNullOrWhiteSpace(options.SecretKey))
        {
            LogNoKey(_logger, operation);
            return Result.Failure<T>(SubscriptionError.ProviderSetup("Stripe is not configured: set StripeOptions.SecretKey."));
        }

        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(ct);
        bounded.CancelAfter(options.CallTimeout > TimeSpan.Zero ? options.CallTimeout : TimeSpan.FromSeconds(15));
        try
        {
            return await call(bounded.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or ExecutionRejectedException
            || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            // A refused connection, a timeout, this call's bound, or the resilience pipeline refusing the call (an
            // attempt or total timeout, an open circuit, the concurrency limit): Stripe is down for now.
            LogUnreachable(_logger, ex, operation);
            return Result.Failure<T>(SubscriptionError.ProviderUnavailable("Stripe could not be reached; try again later."));
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "A Stripe webhook arrived but StripeOptions.WebhookSecret is not set; refused.")]
    private static partial void LogNoWebhookSecret(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Stripe {Operation} skipped: StripeOptions.SecretKey is not set.")]
    private static partial void LogNoKey(ILogger logger, string operation);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stripe answered the {Operation} call with {Status}.")]
    private static partial void LogRefused(ILogger logger, string operation, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stripe answered the {Operation} call with a body that could not be read.")]
    private static partial void LogUnreadable(ILogger logger, string operation);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stripe could not be reached for the {Operation} call.")]
    private static partial void LogUnreachable(ILogger logger, Exception exception, string operation);

    private readonly record struct StripeResponse(HttpStatusCode Status, string Body, string? RetryAfter);
}
