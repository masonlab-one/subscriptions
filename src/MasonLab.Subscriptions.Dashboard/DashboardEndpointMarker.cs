namespace MasonLab.Subscriptions.Dashboard;

/// <summary>Marks the dashboard's own endpoints, under <c>Prefix</c>, so the start-up check finds them among the app's.</summary>
internal sealed record DashboardEndpointMarker(string Prefix);
