using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.SharedKernel.Constants;

namespace MasonLab.Subscriptions.Polar;

/// <summary>
/// Settings for <see cref="PolarPaymentProvider"/>. The access token and webhook secrets are secrets: keep them in a
/// secret store, never in appsettings. They are read on every call, so a rotated value applies without a restart.
/// </summary>
public sealed class PolarOptions
{
    /// <summary>The Polar API version this package was written against, sent as <c>Polar-Version</c>.</summary>
    public const string DefaultApiVersion = "2026-10";

    /// <summary>The provider name this package registers under (<see cref="IPaymentProvider.Name"/>).</summary>
    public const string ProviderName = PaymentProviders.Polar;

    /// <summary>Polar's production API.</summary>
    public static readonly Uri ProductionBaseAddress = new("https://api.polar.sh/");

    /// <summary>Polar's sandbox API, for test organizations and test cards.</summary>
    public static readonly Uri SandboxBaseAddress = new("https://sandbox-api.polar.sh/");

    /// <summary>
    /// The day Polar moved webhook secrets to the plain Standard Webhooks scheme. A secret made before it signs with
    /// its whole UTF-8 bytes; a later one with the base64 key after <c>whsec_</c>.
    /// </summary>
    public static readonly DateTimeOffset StandardWebhooksSecretsSince = new(2026, 9, 8, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The organization access token (<c>polar_oat_…</c>). Scopes: checkouts, customers, customer sessions,
    /// subscriptions, refunds and products (read) as you use them.</summary>
    public string? AccessToken { get; set; }

    /// <summary>Calls <see cref="SandboxBaseAddress"/> instead of <see cref="ProductionBaseAddress"/>.</summary>
    public bool Sandbox { get; set; }

    /// <summary>Overrides the API address (a proxy or a fake server in tests); null uses <see cref="Sandbox"/>.</summary>
    public Uri? BaseAddress { get; set; }

    /// <summary>Sent as <c>Polar-Version</c> on every call. Move it only after checking the changelog for the bodies read here.</summary>
    public string ApiVersion { get; set; } = DefaultApiVersion;

    /// <summary>The webhook endpoint's signing secret (<c>whsec_…</c>). Without it every delivery is refused.</summary>
    public string? WebhookSecret { get; set; }

    /// <summary>When <see cref="WebhookSecret"/> was created; one from before <see cref="StandardWebhooksSecretsSince"/>
    /// signs with its whole bytes. Null means a current secret.</summary>
    public DateTimeOffset? WebhookSecretCreatedAt { get; set; }

    /// <summary>The secret before the last rotation, still accepted until you clear it (both signing schemes are tried).</summary>
    public string? PreviousWebhookSecret { get; set; }

    /// <summary>How far a delivery's <c>webhook-timestamp</c> may be from now before it is refused as a replay.</summary>
    public TimeSpan WebhookTolerance { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The longest one Polar call may take, retries included, before it answers that Polar is unavailable, so an
    /// outage never holds a request or a message handler open.
    /// </summary>
    public TimeSpan CallTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Checkouts ask for a business customer (company name and tax id) when your subscribers are companies.</summary>
    public bool BusinessCustomers { get; set; }

    /// <summary>
    /// Before a checkout for a subscriber who already holds a trialing, active or past-due Polar subscription (the ones
    /// Polar counts), reads whether your Polar organization allows several subscriptions per customer, and refuses the
    /// checkout with <c>ProviderSetup</c> when it does not, rather than sending the buyer to a checkout Polar would turn
    /// down. Needs the <c>organizations:read</c> scope. Off by default: no extra calls.
    /// </summary>
    public bool CheckMultipleSubscriptions { get; set; }

    /// <summary>The address calls go to.</summary>
    public Uri ResolveBaseAddress() => BaseAddress ?? (Sandbox ? SandboxBaseAddress : ProductionBaseAddress);
}
