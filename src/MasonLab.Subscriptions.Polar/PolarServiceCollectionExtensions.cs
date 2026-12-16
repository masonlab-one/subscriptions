using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.Infrastructure.Payments;
using MasonLab.Subscriptions.Polar;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers <see cref="PolarPaymentProvider"/>.</summary>
public static class PolarServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="PolarPaymentProvider"/> as a typed HTTP client and as an <see cref="IPaymentProvider"/>
    /// (for <see cref="PaymentProviderRegistry"/>). Bind <see cref="PolarOptions"/> yourself, for example with
    /// <c>services.AddOptions&lt;PolarOptions&gt;().BindConfiguration("Polar")</c>, or pass <paramref name="configure"/>.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <param name="configure">Sets the options in code; optional.</param>
    /// <returns>
    /// The HTTP client builder, to add handlers. It already carries <see cref="PolarResilience"/>: never add retries for
    /// POST, Polar has no idempotency key.
    /// </returns>
    public static IHttpClientBuilder AddPolarPayments(this IServiceCollection services, Action<PolarOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var options = services.AddOptions<PolarOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        services.TryAddSingleton(TimeProvider.System);
        services.AddTransient<IPaymentProvider>(provider => provider.GetRequiredService<PolarPaymentProvider>());
        return services.AddHttpClient<PolarPaymentProvider>().UsePolarResilience();
    }
}
