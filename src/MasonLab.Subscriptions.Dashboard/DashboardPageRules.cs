namespace MasonLab.Subscriptions.Dashboard;

/// <summary>What a page's id, element and script must look like.</summary>
internal static class DashboardPageRules
{
    public static void Check(DashboardPage page)
    {
        if (page.Id.Length is 0 or > 64 || !page.Id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'))
        {
            throw new ArgumentException($"Page id '{page.Id}' must be 1 to 64 lower-case letters, digits or hyphens.", nameof(page));
        }

        if (string.IsNullOrWhiteSpace(page.Title))
        {
            throw new ArgumentException($"Page '{page.Id}' needs a title.", nameof(page));
        }

        if (!page.Element.Contains('-', StringComparison.Ordinal) || !char.IsAsciiLetterLower(page.Element[0])
            || !page.Element.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '.' or '_'))
        {
            throw new ArgumentException(
                $"Page '{page.Id}': element '{page.Element}' is not a valid custom element name (lower case, starting with a letter, with a hyphen).",
                nameof(page));
        }

        if (string.IsNullOrWhiteSpace(page.Script) || page.Script.StartsWith('/') || page.Script.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException($"Page '{page.Id}': script '{page.Script}' must be a relative path inside the page's files.", nameof(page));
        }
    }

    public static bool HaveUniqueIds(IEnumerable<DashboardPage> pages) =>
        pages.GroupBy(p => p.Id, StringComparer.Ordinal).All(g => g.Count() == 1);
}
