namespace MasonLab.Subscriptions.Dashboard.Data;

/// <summary>About the current read: <c>Fresh</c> is set when the reader pressed Refresh, so cached numbers are read again.</summary>
internal sealed class DashboardRequest
{
    public bool Fresh { get; set; }
}
