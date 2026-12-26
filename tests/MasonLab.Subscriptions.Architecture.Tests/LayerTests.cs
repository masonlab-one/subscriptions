using System.Reflection;
using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using MasonLab.Subscriptions.Infrastructure.Payments;
using MasonLab.Subscriptions.Polar;
using MasonLab.Subscriptions.Stripe;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Architecture.Tests;

/// <summary>
/// The layers point inwards (SharedKernel, then Domain, Application, Infrastructure) and the core takes no framework
/// dependency: the EF Core, Polar and Stripe adapters depend on it, never the other way round. The one package it takes is
/// MasonLab.SharedKernel, the base entity types the domain builds on, which itself depends on nothing.
/// </summary>
public sealed class LayerTests
{
    private const string BaseTypes = "MasonLab.SharedKernel";

    private static readonly Assembly SharedKernel = typeof(SubscriptionError).Assembly;
    private static readonly Assembly Domain = typeof(Subscription).Assembly;
    private static readonly Assembly Application = typeof(IPaymentProvider).Assembly;
    private static readonly Assembly Infrastructure = typeof(PaymentProviderRegistry).Assembly;
    private static readonly Assembly Persistence = typeof(SubscriptionModelBuilderExtensions).Assembly;
    private static readonly Assembly Polar = typeof(PolarPaymentProvider).Assembly;
    private static readonly Assembly Stripe = typeof(StripePaymentProvider).Assembly;

    public static TheoryData<string, string[]> Allowed => new()
    {
        { "SharedKernel", [] },
        { "Domain", ["SharedKernel"] },
        { "Application", ["SharedKernel", "Domain"] },
        { "Infrastructure", ["SharedKernel", "Domain", "Application"] },
    };

    [Theory]
    [MemberData(nameof(Allowed))]
    public void A_layer_references_only_the_layers_inside_it(string layer, string[] allowed)
    {
        var references = Layer(layer).GetReferencedAssemblies().Select(name => name.Name!).ToList();

        references.Where(name => name.StartsWith("MasonLab.", StringComparison.Ordinal) && name != BaseTypes)
            .Should().BeEquivalentTo(allowed.Select(name => $"MasonLab.Subscriptions.{name}"));
    }

    [Theory]
    [MemberData(nameof(Allowed))]
    public void The_core_takes_no_framework_or_package_dependency(string layer, string[] allowed)
    {
        _ = allowed;
        var references = Layer(layer).GetReferencedAssemblies().Select(name => name.Name!).ToList();

        references.Where(name => !name.StartsWith("MasonLab.Subscriptions.", StringComparison.Ordinal))
            .Should().OnlyContain(name => name == BaseTypes || name == "netstandard" || name.StartsWith("System", StringComparison.Ordinal));
    }

    [Fact]
    public void The_domain_builds_on_the_shared_base_types_and_the_innermost_layer_does_not()
    {
        Domain.GetReferencedAssemblies().Select(name => name.Name).Should().Contain(BaseTypes);
        SharedKernel.GetReferencedAssemblies().Select(name => name.Name).Should().NotContain(BaseTypes);
    }

    [Fact]
    public void The_adapters_depend_on_the_core_and_not_on_each_other()
    {
        Assembly[] adapters = [Persistence, Polar, Stripe];
        foreach (var adapter in adapters)
        {
            adapter.GetReferencedAssemblies().Select(name => name.Name).Should()
                .NotContain(adapters.Where(other => other != adapter).Select(other => other.GetName().Name));
        }
    }

    private static Assembly Layer(string name) => name switch
    {
        "SharedKernel" => SharedKernel,
        "Domain" => Domain,
        "Application" => Application,
        "Infrastructure" => Infrastructure,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };
}
