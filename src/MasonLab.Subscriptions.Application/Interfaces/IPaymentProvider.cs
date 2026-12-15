using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Interfaces;

/// <summary>
/// One payment provider: its name, and through the role interfaces it implements, the jobs it does. Failures come back
/// as a <see cref="SubscriptionError"/>, never as an exception: <see cref="SubscriptionErrorCodes.ProviderUnavailable"/>
/// when a retry may succeed, another code for a refusal.
/// </summary>
public interface IPaymentProvider
{
    /// <summary>The provider's name, as <see cref="Subscription.Provider"/> stores it (see <see cref="PaymentProviders"/>).</summary>
    string Name { get; }
}
