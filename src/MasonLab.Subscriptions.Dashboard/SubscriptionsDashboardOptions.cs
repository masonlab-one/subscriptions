namespace MasonLab.Subscriptions.Dashboard;

/// <summary>How the dashboard is served.</summary>
public sealed class SubscriptionsDashboardOptions
{
    /// <summary>Who the dashboard answers; see <see cref="DashboardAccess"/>.</summary>
    public DashboardAccess Access { get; set; }

    /// <summary>The pages other packages added, in the order they were added.</summary>
    public IList<DashboardPage> Pages { get; } = [];
}
