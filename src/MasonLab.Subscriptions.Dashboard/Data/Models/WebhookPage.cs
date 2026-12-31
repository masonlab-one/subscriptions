namespace MasonLab.Subscriptions.Dashboard.Data.Models;

/// <summary>The webhooks list, and how many arrived each of the last seven days.</summary>
internal sealed record WebhookPage(ListPage<WebhookRow> List, IReadOnlyList<DayCount> LastSevenDays);
