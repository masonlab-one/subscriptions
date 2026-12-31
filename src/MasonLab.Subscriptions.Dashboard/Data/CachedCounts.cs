namespace MasonLab.Subscriptions.Dashboard.Data;

/// <summary>A list's tab counts as the cache holds them, with the time they were counted.</summary>
internal sealed record CachedCounts(DateTime AsOf, Dictionary<string, int> Counts);
