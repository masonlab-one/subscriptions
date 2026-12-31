namespace MasonLab.Subscriptions.Dashboard.Data;

/// <summary>How long the overview's numbers and the tab counts stay cached.</summary>
internal sealed record DashboardCacheSettings(TimeSpan Duration);
