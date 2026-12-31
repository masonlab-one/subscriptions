namespace MasonLab.Subscriptions.Dashboard.Data.Models;

/// <summary>The overview's figures, as of <paramref name="AsOf"/>.</summary>
internal sealed record Overview(
    DateTime AsOf,
    IReadOnlyDictionary<string, int> States,
    int TrialsEndingInSevenDays,
    IReadOnlyList<DayCount> RenewalsNextFourteenDays,
    IReadOnlyList<DayCount> WebhooksLastSevenDays,
    int WebhooksFailed,
    int WebhooksUnmatched,
    IReadOnlyList<DisputedPayment> Disputed,
    IReadOnlyList<ProviderView> PausedProviders);
