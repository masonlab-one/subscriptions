using MasonLab.Subscriptions.SharedKernel.Constants;

namespace MasonLab.Subscriptions.Application.Plans.Services;

/// <summary>The credit an immediate upgrade gives for the unused time of the paid period it replaces.</summary>
public static class Proration
{
    /// <summary>
    /// <paramref name="amount"/> times the share of the period still ahead at <paramref name="now"/>, rounded to the
    /// currency's minor unit; zero once the period has ended, never negative.
    /// </summary>
    public static decimal UnusedTimeCredit(decimal amount, string currency, DateTime periodStart, DateTime periodEnd, DateTime now)
    {
        var length = periodEnd - periodStart;
        var remaining = periodEnd - now;
        if (amount <= 0 || length <= TimeSpan.Zero || remaining <= TimeSpan.Zero)
        {
            return 0m;
        }

        var share = remaining >= length ? 1m : (decimal)remaining.Ticks / length.Ticks;
        return CurrencyMinorUnits.Round(amount * share, currency);
    }
}
