namespace MasonLab.Subscriptions.Dashboard;

/// <summary>Who the dashboard answers. It shows billing data, so it never answers everyone by accident.</summary>
public enum DashboardAccess
{
    /// <summary>
    /// Anyone your authorization lets through, once the endpoints require it
    /// (<c>MapSubscriptionsDashboard().RequireAuthorization(...)</c>). Without that: requests straight from this
    /// machine in the Development environment, and nobody (404, with a warning in the log) in any other.
    /// </summary>
    Default = 0,

    /// <summary>Only requests straight from this machine, in every environment, whatever else the endpoints require.</summary>
    LocalRequestsOnly = 1,

    /// <summary>Every request that reaches the endpoints. Choose it only when something in front of them checks who may see it.</summary>
    Open = 2,
}
