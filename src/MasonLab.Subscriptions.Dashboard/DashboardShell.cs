using System.Text;
using Microsoft.Extensions.FileProviders;

namespace MasonLab.Subscriptions.Dashboard;

/// <summary>The embedded shell: its files, and its index page with the base address filled in.</summary>
internal sealed class DashboardShell
{
    private const string BaseTag = "<base href=\"/\">";

    public DashboardShell()
        : this(new ManifestEmbeddedFileProvider(typeof(DashboardShell).Assembly, "client/dist"))
    {
    }

    public DashboardShell(IFileProvider files) => Files = files;

    public IFileProvider Files { get; }

    /// <summary>The index page for a dashboard mounted at <paramref name="basePath"/> (ends with a slash).</summary>
    public string Index(string basePath, string? signInPath = null)
    {
        var file = Files.GetFileInfo("index.html");
        if (!file.Exists)
        {
            throw new InvalidOperationException("The dashboard shell is missing from the package build.");
        }

        using var stream = file.CreateReadStream();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var html = reader.ReadToEnd();
        var encoded = System.Net.WebUtility.HtmlEncode(basePath);
        var signIn = string.IsNullOrEmpty(signInPath)
            ? string.Empty
            : $"\n  <meta name=\"masonlab-dashboard-sign-in\" content=\"{System.Net.WebUtility.HtmlEncode(signInPath)}\">";
        return html.Replace(BaseTag, $"<base href=\"{encoded}\">{signIn}", StringComparison.Ordinal);
    }
}
