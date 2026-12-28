namespace MasonLab.Subscriptions.Dashboard;

/// <summary>A page as the page list sends it to the shell.</summary>
internal sealed record DashboardPageEntry(string Id, string Title, string? Group, int Order, string Element, string Script);
