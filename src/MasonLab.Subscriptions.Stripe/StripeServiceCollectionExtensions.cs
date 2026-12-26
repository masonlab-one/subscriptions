using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.Infrastructure.Payments;
using MasonLab.Subscriptions.Stripe;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers <see cref="StripePaymentProvider"/>.</summary>
public static class StripeServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="StripePaymentProvider"/> as a typed HTTP client and as an <see cref="IPaymentProvider"/>
    /// (for <see cref="PaymentProviderRegistry"/>). Bind <see cref="StripeOptions"/> yourself, for example with
    /// <c>services.AddOptions&lt;StripeOptions&gt;().BindConfiguration("Stripe")</c>, or pass <paramref name="configure"/>.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <param name="configure">Sets the options in code; optional.</param>
    /// <returns>The HTTP client builder, to add handlers. It already carries <see cref="StripeResilience"/>.</returns>
    public static IHttpClientBuilder AddStripePayments(this IServiceCollection services, Action<StripeOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var options = services.AddOptions<StripeOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        services.TryAddSingleton(TimeProvider.System);
        services.AddTransient<IPaymentProvider>(provider => provider.GetRequiredService<StripePaymentProvider>());
        return services.AddHttpClient<StripePaymentProvider>().UseStripeResilience();
    }
}
