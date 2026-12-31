using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MasonLab.Subscriptions.Stripe.Tests;

internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

internal sealed class StaticOptions(StripeOptions value) : IOptionsMonitor<StripeOptions>
{
    public StripeOptions CurrentValue => value;

    public StripeOptions Get(string? name) => value;

    public IDisposable? OnChange(Action<StripeOptions, string?> listener) => null;
}

internal sealed record RecordedRequest(HttpMethod Method, Uri Uri, string? Authorization, string? Version, string? IdempotencyKey, string? Body)
{
    /// <summary>The form body's fields (a name sent twice keeps its last value).</summary>
    public IReadOnlyDictionary<string, string> Form =>
        (Body ?? string.Empty).Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(p => Decode(p[0]), p => p.Length > 1 ? Decode(p[1]) : string.Empty, StringComparer.Ordinal);

    public string PathAndQuery => Uri.GetComponents(UriComponents.PathAndQuery, UriFormat.Unescaped);

    private static string Decode(string value) => Uri.UnescapeDataString(value.Replace('+', ' '));
}

/// <summary>Answers each request from a queue, and records what was sent.</summary>
internal sealed class FakeStripe : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _answers = new();

    public List<RecordedRequest> Requests { get; } = [];

    public FakeStripe Answer(HttpStatusCode status, string body = "{}")
    {
        _answers.Enqueue(_ => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        return this;
    }

    public FakeStripe Throw(Exception exception)
    {
        _answers.Enqueue(_ => throw exception);
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new RecordedRequest(
            request.Method,
            request.RequestUri!,
            request.Headers.Authorization?.ToString(),
            request.Headers.TryGetValues(StripePaymentProvider.VersionHeader, out var v) ? v.Single() : null,
            request.Headers.TryGetValues(StripePaymentProvider.IdempotencyHeader, out var k) ? k.Single() : null,
            body));
        if (_answers.Count == 0)
        {
            throw new InvalidOperationException("No answer queued for " + request.RequestUri);
        }

        return _answers.Dequeue()(request);
    }
}

internal static class Stripe
{
    public static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    public const string Secret = "whsec_test_secret_0123456789";

    public const string SubscriberId = "acct-42";

    public static readonly Guid PriceId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public static readonly Guid SubscriptionId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    public static readonly Guid PurchaseId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    // 2026-12-01T00:00:00Z and 2027-01-01T00:00:00Z.
    public const long PeriodStart = 1796083200;

    public const long PeriodEnd = 1798761600;

    public static StripeOptions Options(Action<StripeOptions>? change = null)
    {
        var options = new StripeOptions
        {
            SecretKey = "sk_test_key",
            BaseAddress = new Uri("https://stripe.test/"),
            WebhookSecret = Secret,
        };
        change?.Invoke(options);
        return options;
    }

    public static StripePaymentProvider Provider(FakeStripe fake, StripeOptions? options = null) =>
        new(new HttpClient(fake), new StaticOptions(options ?? Options()), new FixedClock(Now), NullLogger<StripePaymentProvider>.Instance);

    public static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    public static Dictionary<string, string> SignedHeaders(string secret, string body, DateTimeOffset? at = null, string headerName = "Stripe-Signature")
    {
        var signed = StripeWebhookVerifier.Sign(secret, at ?? Now, Encoding.UTF8.GetBytes(body));
        return new Dictionary<string, string> { [headerName] = signed[StripeWebhookVerifier.SignatureHeader] };
    }

    public static string Event(string type, string data, string id = "evt_1") =>
        $$$"""{"id":"{{{id}}}","object":"event","type":"{{{type}}}","created":{{{Now.ToUnixTimeSeconds()}}},"data":{"object":{{{data}}}}}""";

    public static string SubscriptionJson(
        string status = "active", string price = "price_basic", int quantity = 1, string extra = "", string schedule = "null", string pending = "null") => $$"""
        {
          "id": "sub_1",
          "object": "subscription",
          "customer": "cus_1",
          "status": "{{status}}",{{extra}}
          "cancel_at_period_end": false,
          "cancel_at": null,
          "ended_at": null,
          "schedule": {{schedule}},
          "pending_update": {{pending}},
          "latest_invoice": "in_latest",
          "items": { "object": "list", "data": [ {
            "id": "si_1",
            "price": { "id": "{{price}}", "recurring": { "interval": "month", "interval_count": 1 } },
            "quantity": {{quantity}},
            "current_period_start": {{PeriodStart}},
            "current_period_end": {{PeriodEnd}}
          } ] },
          "metadata": { "subscriber_id": "{{SubscriberId}}", "price_id": "{{PriceId}}", "subscription_id": "{{SubscriptionId}}" }
        }
        """;

    public static string InvoiceJson(string billingReason = "subscription_cycle", string lines = "", string subscription = "\"sub_1\"") => $$"""
        {
          "id": "in_1",
          "object": "invoice",
          "customer": "cus_1",
          "currency": "usd",
          "amount_paid": 900,
          "billing_reason": "{{billingReason}}",
          "period_start": 1793491200,
          "period_end": {{PeriodStart}},
          "status_transitions": { "paid_at": {{PeriodStart + 60}} },
          "total_discount_amounts": [ { "amount": 100, "discount": "di_1" } ],
          "parent": { "type": "subscription_details", "subscription_details": {
            "subscription": {{subscription}},
            "metadata": { "subscriber_id": "{{SubscriberId}}", "subscription_id": "{{SubscriptionId}}" } } },
          "lines": { "object": "list", "data": [ {{(lines.Length > 0 ? lines : $$"""
            { "id": "il_1", "amount": 1000, "quantity": 3, "period": { "start": {{PeriodStart}}, "end": {{PeriodEnd}} },
              "parent": { "type": "subscription_item_details", "subscription_item_details": { "proration": false, "subscription": "sub_1" } } }
            """)}} ] }
        }
        """;
}
