using MasonLab.Subscriptions.Application.Billing.Models;
using MasonLab.Subscriptions.Application.Invoices.Services;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Hosting.Application.Models;

/// <summary>How hosting processes webhooks, sweeps and reconciles.</summary>
public sealed class SubscriptionHostingOptions
{
    /// <summary>How long a worker holds a webhook delivery: longer than processing one takes. Default 10 minutes.</summary>
    public TimeSpan WebhookLease { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Waits between retries of a delivery that failed for a reason that may pass; once they run out, it is
    /// <see cref="WebhookOutcome.Failed"/>. Default 1, 5 and 30 seconds.
    /// </summary>
    public IList<TimeSpan> RetryDelays { get; } = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)];

    /// <summary>A delivery still pending this long after it arrived is handed to the dispatcher again. Default 15 minutes.</summary>
    public TimeSpan StaleAfter { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>How long a provider is left alone after it answers unavailable without a Retry-After. Default 30 seconds.</summary>
    public TimeSpan ProviderCooldown { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>How many rows a sweep, reconcile or polling batch takes. Default 100.</summary>
    public int BatchSize { get; set; } = 100;

    /// <summary>How long a sweep holds a claimed subscription. Default 5 minutes.</summary>
    public TimeSpan SweepLease { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// When a provider-billed subscription reaches its period end before the provider's renewal arrives, the sweep looks
    /// again after this long instead of on every run. Default 1 hour.
    /// </summary>
    public TimeSpan ProviderRenewalRecheck { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Notice and overdue days for the sweep. Default <see cref="BillingDials.Defaults"/>.</summary>
    public BillingDials Dials { get; set; } = BillingDials.Defaults;

    /// <summary>Days a manual renewal invoice has before it is due. Default 7.</summary>
    public int ManualInvoiceDueDays { get; set; } = 7;

    /// <summary>The prefix for invoice numbers hosting draws. Default <see cref="InvoiceNumber.DefaultPrefix"/>.</summary>
    public string InvoiceNumberPrefix { get; set; } = InvoiceNumber.DefaultPrefix;

    /// <summary>The payment method recorded for a provider's paid order. Default <c>provider</c>.</summary>
    public string ProviderPaymentMethod { get; set; } = "provider";

    /// <summary>What a lost dispute does to the subscription. Default <see cref="LostDisputePolicy.Flag"/>.</summary>
    public LostDisputePolicy LostDisputePolicy { get; set; } = LostDisputePolicy.Flag;

    /// <summary>
    /// How far back reconciliation looks for subscriptions still waiting for their first payment, to ask a provider that
    /// can list a subscriber's subscriptions whether it started one (its webhooks all lost). Older ones are taken as
    /// abandoned checkouts. Default 7 days; zero turns the search off.
    /// </summary>
    public TimeSpan RecoverFirstPaymentsWithin { get; set; } = TimeSpan.FromDays(7);

    /// <summary>Built-in worker only: how often it looks for due webhook deliveries. Default 5 seconds.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Built-in worker only: how often it sweeps. Default 1 minute.</summary>
    public TimeSpan SweepInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Built-in worker only: the time of day (UTC) it reconciles. Default 04:00.</summary>
    public TimeSpan ReconcileTimeOfDay { get; set; } = TimeSpan.FromHours(4);

    /// <summary>The retry time for a delivery after its <paramref name="attempts"/>th failed try, or null when they ran out.</summary>
    /// <param name="attempts">Failed tries so far, including this one.</param>
    /// <param name="now">Now (UTC).</param>
    /// <param name="notBefore">An earlier answer's own earliest retry time, such as a Retry-After.</param>
    /// <returns>When to try again, or null to give up.</returns>
    public DateTime? NextAttempt(int attempts, DateTime now, DateTime? notBefore)
    {
        if (attempts < 1 || attempts > RetryDelays.Count)
        {
            return null;
        }

        var at = now + RetryDelays[attempts - 1];
        return notBefore is { } later && later > at ? later : at;
    }
}
