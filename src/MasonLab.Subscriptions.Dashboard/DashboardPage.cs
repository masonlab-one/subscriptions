using Microsoft.Extensions.FileProviders;

namespace MasonLab.Subscriptions.Dashboard;

/// <summary>
/// A page that a package adds to the dashboard. The page is a custom element: <see cref="Script"/> defines
/// <see cref="Element"/>, and the dashboard places that element in its content area. The element gets the dashboard's
/// address in its <c>apiBase</c> property and <c>light</c> or <c>dark</c> in its <c>theme</c> attribute.
/// </summary>
/// <param name="Id">The page's address under <c>p/</c>: lower-case letters, digits and hyphens.</param>
/// <param name="Title">The name shown in the menu.</param>
/// <param name="Element">The custom element's tag name; it must contain a hyphen.</param>
/// <param name="Script">The JavaScript module, as a path in <paramref name="Assets"/>, that defines the element.</param>
/// <param name="Assets">Where the page's files come from, usually an embedded file provider of the package.</param>
public sealed record DashboardPage(string Id, string Title, string Element, string Script, IFileProvider Assets)
{
    /// <summary>The menu group the page sits in; <see langword="null"/> for none.</summary>
    public string? Group { get; init; }

    /// <summary>The page's place in the menu: lower comes first, then by title.</summary>
    public int Order { get; init; }
}
