namespace MasonLab.Subscriptions.Dashboard.Data.Models;

/// <summary>How many things fall on one day (UTC).</summary>
internal sealed record DayCount(DateOnly Day, int Count);
