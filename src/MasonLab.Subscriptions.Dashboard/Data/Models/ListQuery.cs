namespace MasonLab.Subscriptions.Dashboard.Data.Models;

/// <summary>
/// Filters and page of a list request: <c>Tab</c> is a state, status or outcome name (null for all), <c>Provider</c>
/// limits to one provider, <c>Search</c> is text to look for, and <c>Page</c> counts from 1.
/// </summary>
internal sealed record ListQuery(string? Tab, string? Provider, string? Search, int Page)
{
    public const int PageSize = 25;

    public int Skip => (Math.Max(Page, 1) - 1) * PageSize;

    /// <summary>Tab counts already known (from the cache), so the reader skips counting.</summary>
    public IReadOnlyDictionary<string, int>? Counts { get; init; }

    /// <summary>When <see cref="Counts"/> were counted.</summary>
    public DateTime? CountsAsOf { get; init; }
}
