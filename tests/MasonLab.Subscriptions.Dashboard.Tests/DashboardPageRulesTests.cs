using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace MasonLab.Subscriptions.Dashboard.Tests;

public sealed class DashboardPageRulesTests
{
    [Theory]
    [InlineData("Tools", "test-page", "page.js")]
    [InlineData("to ols", "test-page", "page.js")]
    [InlineData("", "test-page", "page.js")]
    [InlineData("tools", "testpage", "page.js")]
    [InlineData("tools", "Test-page", "page.js")]
    [InlineData("tools", "1-page", "page.js")]
    [InlineData("tools", "test-page", "/page.js")]
    [InlineData("tools", "test-page", "../page.js")]
    [InlineData("tools", "test-page", "")]
    public void Bad_ids_elements_and_scripts_are_refused_when_added(string id, string element, string script)
    {
        var builder = new ServiceCollection().AddSubscriptionsDashboard();

        var add = () => builder.AddPage(new DashboardPage(id, "Tools", element, script, DashboardHost.PageFiles()));

        add.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void A_page_without_a_title_is_refused()
    {
        var builder = new ServiceCollection().AddSubscriptionsDashboard();

        var add = () => builder.AddPage(new DashboardPage("tools", " ", "test-page", "page.js", DashboardHost.PageFiles()));

        add.Should().Throw<ArgumentException>().WithMessage("*needs a title*");
    }
}
