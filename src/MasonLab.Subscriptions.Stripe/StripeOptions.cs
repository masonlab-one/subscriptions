using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.SharedKernel.Constants;

namespace MasonLab.Subscriptions.Stripe;

/// <summary>
/// Settings for <see cref="StripePaymentProvider"/>. Bind them from configuration (<c>"Stripe"</c>) and keep the keys
/// in a secret store.
/// </summary>
public sealed class StripeOptions
{
    /// <summary>The Stripe API version this package was written against, sent as <c>Stripe-Version</c>.</summary>
    public const string DefaultApiVersion = "2026-12-16.endive";

    /// <summary>The provider name this package registers under (<see cref="IPaymentProvider.Name"/>).</summary>
    public const string ProviderName = PaymentProviders.Stripe;

    /// <summary>Stripe's API, for live and test mode alike (the key decides which).</summary>
    public static readonly Uri ProductionBaseAddress = new("https://api.stripe.com/");

    /// <summary>
    /// The secret or restricted key (<c>sk_…</c> or <c>rk_…</c>; a test-mode key for test mode). A restricted key needs
    /// write access to Checkout Sessions, Customer portal, Subscriptions, Subscription schedules, Invoices and Refunds,
    /// and read access to Prices and Products, as you use them.
    /// </summary>
    public string? SecretKey { get; set; }

    /// <summary>Overrides the API address (a proxy or a fake server in tests); null uses <see cref="ProductionBaseAddress"/>.</summary>
    public Uri? BaseAddress { get; set; }

    /// <summary>
    /// Sent as <c>Stripe-Version</c> on every call. Move it only after checking the changelog for the bodies read here,
    /// and set your webhook endpoint to the same version, since events are rendered in the endpoint's version.
    /// </summary>
    public string ApiVersion { get; set; } = DefaultApiVersion;

    /// <summary>The webhook endpoint's signing secret (<c>whsec_…</c>). Without it every delivery is refused.</summary>
    public string? WebhookSecret { get; set; }

    /// <summary>The secret before the last roll, still accepted until you clear it.</summary>
    public string? PreviousWebhookSecret { get; set; }

    /// <summary>How far a delivery's signed timestamp may be from now before it is refused as a replay.</summary>
    public TimeSpan WebhookTolerance { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The longest one call may take, retries included; past it the call answers <c>ProviderUnavailable</c>. Keep it
    /// short: it runs inside your request or your queue's message.
    /// </summary>
    public TimeSpan CallTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Checkouts turn on Stripe Tax (<c>automatic_tax</c>). Stripe is not a merchant of record: registering for tax and
    /// filing returns stay yours, and Stripe Tax must be set up in your dashboard.
    /// </summary>
    public bool AutomaticTax { get; set; }

    /// <summary>Checkouts collect the buyer's tax id when your subscribers are companies.</summary>
    public bool BusinessCustomers { get; set; }

    /// <summary>The address calls go to.</summary>
    public Uri ResolveBaseAddress() => BaseAddress ?? ProductionBaseAddress;
}
