using AwesomeAssertions;
using MasonLab.Subscriptions.Hosting.Application.Services;
using MasonLab.Subscriptions.Polar;
using MasonLab.Subscriptions.Stripe;

namespace MasonLab.Subscriptions.Architecture.Tests;

/// <summary>
/// Hosting keeps its layers in folders: its contracts and services know nothing of EF Core, and the package takes no
/// host framework, so an app can run its units of work from any queue or scheduler.
/// </summary>
public sealed class HostingLayerTests
{
    private static readonly System.Reflection.Assembly Hosting = typeof(WebhookProcessor).Assembly;

    [Fact]
    public void Hosting_takes_no_framework_beyond_ef_core_and_the_microsoft_extensions_abstractions()
    {
        var references = Hosting.GetReferencedAssemblies().Select(name => name.Name!).ToList();

        references.Should().OnlyContain(name =>
            name.StartsWith("MasonLab.", StringComparison.Ordinal)
            || name.StartsWith("System", StringComparison.Ordinal)
            || name == "netstandard"
            || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal));
        references.Should().NotContain(typeof(PolarPaymentProvider).Assembly.GetName().Name);
        references.Should().NotContain(typeof(StripePaymentProvider).Assembly.GetName().Name);
    }

    [Theory]
    [InlineData("SharedKernel")]
    [InlineData("Application")]
    public void The_inner_folders_do_not_use_ef_core_or_the_outer_folders(string folder)
    {
        var root = Path.Combine(SourceRoot().FullName, "MasonLab.Subscriptions.Hosting", folder);
        var offenders = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(file => File.ReadLines(file).Any(line =>
                line.StartsWith("using Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
                || line.StartsWith("using MasonLab.Subscriptions.EntityFrameworkCore", StringComparison.Ordinal)
                || line.StartsWith("using MasonLab.Subscriptions.Hosting.Infrastructure", StringComparison.Ordinal)
                || line.StartsWith("using MasonLab.Subscriptions.Hosting.Persistence", StringComparison.Ordinal)))
            .Select(Path.GetFileName);

        offenders.Should().BeEmpty();
    }

    private static DirectoryInfo SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && directory.GetFiles("*.slnx").Length == 0)
        {
            directory = directory.Parent;
        }

        directory.Should().NotBeNull("the tests must run from inside the repository");
        return new DirectoryInfo(Path.Combine(directory!.FullName, "src"));
    }
}
