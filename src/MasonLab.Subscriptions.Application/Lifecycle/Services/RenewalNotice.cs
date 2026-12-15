using System.Globalization;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Application.Lifecycle.Services;

/// <summary>
/// Which renewals subscribers are told about ahead: every yearly one, and any whose price changes (a repriced plan, a new
/// currency or a scheduled change), unless the subscriber is on a contract or the renewal bills nothing.
/// </summary>
public static class RenewalNotice
{
    /// <summary>
    /// True when the renewal from <paramref name="current"/> to <paramref name="renewal"/> is announced; a renewal that
    /// charges other than the current period did (an introductory price or a coupon ending) counts as a price change.
    /// </summary>
    public static bool Applies(BillingMode mode, Price? current, Price? renewal, bool chargeChanges = false) =>
        mode == BillingMode.Subscription
        && renewal is not null
        && (renewal.Amount > 0 || renewal.IsPerUnit)
        && (renewal.Interval == BillingInterval.Yearly || renewal.Id != current?.Id || chargeChanges);

    /// <summary>The change key: one reminder per cycle, renewal date and price, so a later price change is told again.</summary>
    public static string ChangeKey(Subscription subscription, Price renewal)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(renewal);
        return string.Create(CultureInfo.InvariantCulture, $"{subscription.PeriodEnd:O}:{renewal.Id}");
    }
}
