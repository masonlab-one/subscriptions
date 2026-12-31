namespace MasonLab.Subscriptions.Dashboard.Data.Models;

/// <summary>
/// One page of a list: <c>Total</c> rows match the filters, <c>Counts</c> gives each tab's size (ignoring the tab
/// filter itself), and <c>Items</c> holds this page's rows. <c>CountsAsOf</c> is set when the counts came from the
/// cache: the time they were counted.
/// </summary>
internal sealed record ListPage<T>(
    int Total, IReadOnlyDictionary<string, int> Counts, IReadOnlyList<T> Items, DateTime? CountsAsOf = null);
