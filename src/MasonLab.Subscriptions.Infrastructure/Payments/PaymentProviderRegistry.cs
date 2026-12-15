using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Infrastructure.Payments;

/// <summary>
/// The payment providers you registered, looked up by the name a subscription stores and in the role a job needs.
/// </summary>
public sealed class PaymentProviderRegistry
{
    private readonly Dictionary<string, IPaymentProvider> _providers = new(StringComparer.Ordinal);

    /// <summary>Registers <paramref name="providers"/>; two with one name are refused.</summary>
    /// <param name="providers">The providers, each under its own <see cref="IPaymentProvider.Name"/>.</param>
    /// <exception cref="ArgumentException">Two providers share a name, or a name is not valid.</exception>
    public PaymentProviderRegistry(IEnumerable<IPaymentProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        foreach (var provider in providers)
        {
            if (!PaymentProviders.IsValidName(provider.Name))
            {
                throw new ArgumentException($"'{provider.Name}' is not a valid payment provider name.", nameof(providers));
            }

            if (!_providers.TryAdd(provider.Name, provider))
            {
                throw new ArgumentException($"Two payment providers are named '{provider.Name}'.", nameof(providers));
            }
        }
    }

    /// <summary>The registered provider names.</summary>
    public IReadOnlyCollection<string> Names => _providers.Keys;

    /// <summary>
    /// The provider named <paramref name="name"/> in role <typeparamref name="TRole"/>: a conflict when none is
    /// registered or it does not do that job.
    /// </summary>
    /// <typeparam name="TRole">The role interface the job needs.</typeparam>
    /// <param name="name">The provider name.</param>
    /// <returns>The provider, or the refusal.</returns>
    public Result<TRole> Resolve<TRole>(string name)
        where TRole : class, IPaymentProvider
    {
        if (!_providers.TryGetValue(name, out var provider))
        {
            return Result.Failure<TRole>(SubscriptionError.Conflict($"No payment provider named '{name}' is registered."));
        }

        return provider is TRole role
            ? Result.Success(role)
            : Result.Failure<TRole>(SubscriptionError.Conflict($"The {name} payment provider does not do that."));
    }

    /// <summary>The provider <paramref name="subscription"/> is billed by, in role <typeparamref name="TRole"/>.</summary>
    /// <typeparam name="TRole">The role interface the job needs.</typeparam>
    /// <param name="subscription">The subscription.</param>
    /// <returns>The provider, or the refusal.</returns>
    public Result<TRole> Resolve<TRole>(Subscription subscription)
        where TRole : class, IPaymentProvider
    {
        ArgumentNullException.ThrowIfNull(subscription);
        return Resolve<TRole>(subscription.Provider);
    }

    /// <summary>The provider named <paramref name="name"/> in role <typeparamref name="TRole"/>, or null.</summary>
    /// <typeparam name="TRole">The role interface the job needs.</typeparam>
    /// <param name="name">The provider name.</param>
    /// <returns>The provider, or null when none does that job.</returns>
    public TRole? TryResolve<TRole>(string name)
        where TRole : class, IPaymentProvider =>
        _providers.GetValueOrDefault(name) as TRole;

    /// <summary>
    /// The checkout a subscriber pays through: the one billing <paramref name="subscription"/> when it sells online, else
    /// the one online checkout registered; a conflict when none or several are.
    /// </summary>
    /// <param name="subscription">The subscription being paid for.</param>
    /// <returns>The checkout, or the refusal.</returns>
    public Result<IPaymentCheckout> ResolveCheckout(Subscription subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        if (TryResolve<IPaymentCheckout>(subscription.Provider) is { } own)
        {
            return Result.Success(own);
        }

        var online = _providers.Values.OfType<IPaymentCheckout>().ToList();
        if (online.Count == 1)
        {
            return Result.Success(online[0]);
        }

        var why = online.Count == 0
            ? "No online checkout is registered; this subscription is billed by hand."
            : "Several online checkouts are registered; bind the subscription to one first.";
        return Result.Failure<IPaymentCheckout>(SubscriptionError.Conflict(why));
    }
}
