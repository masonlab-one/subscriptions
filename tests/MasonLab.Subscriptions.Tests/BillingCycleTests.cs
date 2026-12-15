using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Lifecycle.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Tests;

/// <summary>The prompt a subscriber sees for each access state and billing mode.</summary>
public sealed class BillingCycleTests
{
    [Theory]
    [InlineData(SubscriptionState.Trialing, BillingMode.Subscription, BillingPrompt.None)]
    [InlineData(SubscriptionState.Active, BillingMode.Subscription, BillingPrompt.None)]
    [InlineData(SubscriptionState.PastDue, BillingMode.Subscription, BillingPrompt.None)]
    [InlineData(SubscriptionState.Grace, BillingMode.Subscription, BillingPrompt.Payment)]
    [InlineData(SubscriptionState.Locked, BillingMode.Subscription, BillingPrompt.Payment)]
    [InlineData(SubscriptionState.Locked, BillingMode.Contract, BillingPrompt.ContactOperator)]
    public void The_prompt_asks_for_payment_or_the_operator(SubscriptionState state, BillingMode mode, BillingPrompt prompt) =>
        BillingCycle.PromptFor(Subscription.AccessFor(state), mode).Should().Be(prompt);

    [Fact]
    public void A_scheduled_price_is_the_basis_for_the_next_renewal()
    {
        var plan = Guid.NewGuid();
        var current = Price.Create(plan, "USD", BillingInterval.Monthly, 10m).Value!;
        var scheduled = Price.Create(plan, "USD", BillingInterval.Yearly, 100m).Value!;

        BillingCycle.RenewalBasis(scheduled, current).Should().BeSameAs(scheduled);
        BillingCycle.RenewalBasis(null, current).Should().BeSameAs(current);
    }
}
