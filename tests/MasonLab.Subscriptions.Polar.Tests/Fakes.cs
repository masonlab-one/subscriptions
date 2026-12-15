using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MasonLab.Subscriptions.Polar.Tests;

internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

internal sealed class StaticOptions(PolarOptions value) : IOptionsMonitor<PolarOptions>
{
    public PolarOptions CurrentValue => value;

    public PolarOptions Get(string? name) => value;

    public IDisposable? OnChange(Action<PolarOptions, string?> listener) => null;
}

internal sealed record RecordedRequest(HttpMethod Method, Uri Uri, string? Authorization, string? Version, string? Body)
{
    public JsonElement Json => Polar.Parse(Body ?? "{}");
}

/// <summary>Answers each request from a queue (or a fallback), and records what was sent.</summary>
internal sealed class FakePolar : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _answers = new();

    public List<RecordedRequest> Requests { get; } = [];

    public FakePolar Answer(HttpStatusCode status, string body = "{}", params (string Name, string Value)[] headers)
    {
        _answers.Enqueue(_ =>
        {
            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            foreach (var (name, value) in headers)
            {
                response.Headers.TryAddWithoutValidation(name, value);
            }

            return response;
        });
        return this;
    }

    public FakePolar Throw(Exception exception)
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
            request.Headers.TryGetValues(PolarPaymentProvider.VersionHeader, out var v) ? v.Single() : null,
            body));
        if (_answers.Count == 0)
        {
            throw new InvalidOperationException("No answer queued for " + request.RequestUri);
        }

        return _answers.Dequeue()(request);
    }
}

internal static class Polar
{
    public static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    public static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    // A Standard Webhooks secret: whsec_ + base64 of the key bytes.
    public static readonly byte[] KeyBytes = Encoding.UTF8.GetBytes("test-signing-key-0123456789abcdef");

    public static readonly string Secret = "whsec_" + Convert.ToBase64String(KeyBytes);

    public static PolarOptions Options(Action<PolarOptions>? change = null)
    {
        var options = new PolarOptions
        {
            AccessToken = "polar_oat_test",
            BaseAddress = new Uri("https://polar.test/"),
            WebhookSecret = Secret,
        };
        change?.Invoke(options);
        return options;
    }

    public static PolarPaymentProvider Provider(FakePolar fake, PolarOptions? options = null) =>
        new(new HttpClient(fake), new StaticOptions(options ?? Options()), new FixedClock(Now), NullLogger<PolarPaymentProvider>.Instance);

    public static Dictionary<string, string> SignedHeaders(byte[] key, string body, string id = "msg_1", DateTimeOffset? at = null)
    {
        var timestamp = (at ?? Now).ToUnixTimeSeconds();
        var signature = Convert.ToBase64String(PolarWebhookVerifier.Sign(key, id, timestamp, Encoding.UTF8.GetBytes(body)));
        return new Dictionary<string, string>
        {
            [PolarWebhookVerifier.IdHeader] = id,
            [PolarWebhookVerifier.TimestampHeader] = timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture),
            [PolarWebhookVerifier.SignatureHeader] = "v1," + signature,
        };
    }

    public static string Event(string type, string data) => $$"""{"type":"{{type}}","timestamp":"2026-12-01T12:00:00Z","data":{{data}}}""";

    public const string SubscriberId = "acct-42";

    public static readonly Guid PriceId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public static readonly Guid SubscriptionId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    public static readonly Guid PurchaseId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    public static string SubscriptionJson(string status = "active", string? endedAt = null, bool cancelAtPeriodEnd = false) => $$"""
        {
          "id": "sub_1",
          "customer_id": "cus_1",
          "product_id": "prod_1",
          "status": "{{status}}",
          "cancel_at_period_end": {{(cancelAtPeriodEnd ? "true" : "false")}},
          "current_period_start": "2026-12-01T00:00:00Z",
          "current_period_end": "2027-01-01T00:00:00Z",
          "ended_at": {{(endedAt is null ? "null" : $"\"{endedAt}\"")}},
          "created_at": "2026-11-01T00:00:00Z",
          "modified_at": "2026-12-01T00:00:05Z",
          "customer": { "id": "cus_1", "external_id": "{{SubscriberId}}" },
          "metadata": { "subscriber_id": "{{SubscriberId}}", "price_id": "{{PriceId}}", "subscription_id": "{{SubscriptionId}}" }
        }
        """;
}
