namespace MasonLab.Subscriptions.Dashboard;

/// <summary>How the dashboard is served.</summary>
public sealed class SubscriptionsDashboardOptions
{
    /// <summary>Who the dashboard answers; see <see cref="DashboardAccess"/>.</summary>
    public DashboardAccess Access { get; set; }

    /// <summary>
    /// Where the dashboard sends a reader whose sign-in has ended, such as <c>/account/login</c>: an address on this
    /// app (starting with <c>/</c>, the app's path base is added) or a full address. The dashboard adds
    /// <c>returnUrl</c> with the page the reader was on. Without it, the dashboard asks the reader to sign in again
    /// and offers to reload the page, which lets the app's own sign-in take over.
    /// </summary>
    public string? SignInPath { get; set; }

    /// <summary>The pages other packages added, in the order they were added.</summary>
    public IList<DashboardPage> Pages { get; } = [];
}
