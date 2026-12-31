using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Application.Providers.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.Infrastructure.Payments;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Tests;

/// <summary>A plan or seat change made at the provider reaches the subscription on an event, never on a reconciliation.</summary>
public sealed class ProviderPlanSyncTests
{
    private static readonly DateTime Start = new(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly Plan _basic = new("Basic");
    private readonly Plan _team = new("Team");
    private readonly Price _basicPrice;
    private readonly Price _teamPrice;

    public ProviderPlanSyncTests()
    {
        _basicPrice = Linked(Price.Create(_basic.Id, "USD", BillingInterval.Monthly, 10m).Value!, "prod_basic");
        _teamPrice = Linked(
            Price.CreatePerUnit(_team.Id, "USD", BillingInterval.Monthly, 0m, new PriceUnitTerms(5m, 0, null, null, null, [])).Value!,
            "prod_team");
    }

    [Fact]
    public void Finds_the_price_that_lists_the_providers_id_for_that_provider_only()
    {
        Price[] prices = [_basicPrice, _teamPrice];

        ProviderPlanSync.FindPrice(prices, PaymentProviders.Polar, "prod_team").Should().BeSameAs(_teamPrice);
        ProviderPlanSync.FindPrice(prices, "Stripe", "prod_team").Should().BeNull();
        ProviderPlanSync.FindPrice(prices, PaymentProviders.Polar, "prod_other").Should().BeNull();
        ProviderPlanSync.FindPrice(prices, PaymentProviders.Polar, null).Should().BeNull();
    }

    [Fact]
    public void A_report_on_another_price_moves_the_plan_with_its_seats()
    {
        var subscription = new Subscription("org-1", _basic.Id, _basicPrice.Id, PaymentProviders.Polar);

        ProviderPlanSync.Apply(subscription, _teamPrice, Report("prod_team", 4), ProviderSyncMode.Event).Should().Be(ProviderSyncOutcome.Changed);

        subscription.PlanId.Should().Be(_team.Id);
        subscription.PriceId.Should().Be(_teamPrice.Id);
        subscription.Quantity.Should().Be(4);
        ProviderPlanSync.Apply(subscription, _teamPrice, Report("prod_team", 4), ProviderSyncMode.Event).Should().Be(ProviderSyncOutcome.Unchanged);
    }

    [Fact]
    public void A_report_with_other_seats_changes_only_the_quantity()
    {
        var subscription = new Subscription("org-1", _team.Id, _teamPrice.Id, PaymentProviders.Polar);
        subscription.ChangeQuantity(2);
        var version = subscription.EntitlementVersion;

        ProviderPlanSync.Apply(subscription, _teamPrice, Report("prod_team", 6), ProviderSyncMode.Event).Should().Be(ProviderSyncOutcome.Changed);

        subscription.Quantity.Should().Be(6);
        subscription.EntitlementVersion.Should().Be(version + 1);
        ProviderPlanSync.Apply(subscription, _teamPrice, Report("prod_team", null), ProviderSyncMode.Event)
            .Should().Be(ProviderSyncOutcome.Unchanged, "a provider that does not report seats keeps yours");
    }

    [Fact]
    public void A_reconciliation_reports_a_move_as_drift_and_leaves_the_subscription()
    {
        var subscription = new Subscription("org-1", _basic.Id, _basicPrice.Id, PaymentProviders.Polar);

        ProviderPlanSync.Apply(subscription, _teamPrice, Report("prod_team", 3), ProviderSyncMode.Reconciliation).Should().Be(ProviderSyncOutcome.Drift);

        subscription.PriceId.Should().Be(_basicPrice.Id);
    }

    [Fact]
    public void A_provider_price_you_have_not_linked_is_not_followed()
    {
        var subscription = new Subscription("org-1", _basic.Id, _basicPrice.Id, PaymentProviders.Polar);

        ProviderPlanSync.Apply(subscription, null, Report("prod_unknown", 3), ProviderSyncMode.Event).Should().Be(ProviderSyncOutcome.Unchanged);

        subscription.PriceId.Should().Be(_basicPrice.Id);
    }

    [Fact]
    public void A_first_report_on_an_unlinked_product_is_refused_unless_the_bound_subscription_is_already_active()
    {
        var report = Report("prod_unknown", null);
        var incomplete = new Subscription("org-1", _basic.Id, _basicPrice.Id, PaymentProviders.Polar);
        var trialing = new Subscription("org-1", _basic.Id, _basicPrice.Id);
        trialing.StartTrial(Start, Start.AddDays(14)).Should().BeNull();
        var active = new Subscription("org-1", _basic.Id, _basicPrice.Id);
        active.Activate(Start, Start.AddMonths(1)).Should().BeNull();

        var refused = ProviderPlanSync.CheckFirstReport(incomplete, null, report)!;
        refused.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        refused.Message.Should().Contain("prod_unknown");
        ProviderPlanSync.CheckFirstReport(trialing, null, report).Should().NotBeNull();
        ProviderPlanSync.CheckFirstReport(active, null, report).Should().NotBeNull("the provider subscription is new to it");

        incomplete.BindProvider(PaymentProviders.Polar, "cus_1", "sub_1").Should().BeNull();
        active.BindProvider(PaymentProviders.Polar, "cus_1", "sub_1").Should().BeNull();
        ProviderPlanSync.CheckFirstReport(incomplete, null, report).Should().NotBeNull("binding it grants nothing");
        ProviderPlanSync.CheckFirstReport(active, null, report).Should().BeNull();
    }

    [Fact]
    public void A_first_report_passes_on_a_linked_product_without_a_product_or_once_a_report_was_applied()
    {
        var subscription = new Subscription("org-1", _basic.Id, _basicPrice.Id, PaymentProviders.Polar);

        ProviderPlanSync.CheckFirstReport(subscription, _teamPrice, Report("prod_team", 1)).Should().BeNull();
        ProviderPlanSync.CheckFirstReport(subscription, null, Report("prod_x", null) with { ProductId = null }).Should().BeNull();

        subscription.BindProvider(PaymentProviders.Polar, "cus_1", "sub_1").Should().BeNull();
        subscription.RecordProviderReport(Start);
        ProviderPlanSync.CheckFirstReport(subscription, null, Report("prod_unknown", null)).Should().BeNull();
    }

    [Fact]
    public void Fewer_seats_scheduled_at_the_provider_are_scheduled_for_the_renewal()
    {
        var subscription = new Subscription("org-1", _team.Id, _teamPrice.Id, PaymentProviders.Polar);
        subscription.Activate(Start, Start.AddMonths(1));
        subscription.ChangeQuantity(5);
        var report = Report("prod_team", 5) with { PendingChange = new ProviderPendingChange(null, 4, false, Start.AddMonths(1)) };

        ProviderPlanSync.Apply(subscription, _teamPrice, report, ProviderSyncMode.Event).Should().Be(ProviderSyncOutcome.Unchanged);
        ProviderPlanSync.ApplyPending(subscription, null, report, ProviderSyncMode.Event).Should().Be(ProviderSyncOutcome.Changed);

        subscription.Quantity.Should().Be(5, "the seats paid for are kept until the renewal");
        subscription.PendingQuantity.Should().Be(4);
        ProviderPlanSync.ApplyPending(subscription, null, report, ProviderSyncMode.Event).Should().Be(ProviderSyncOutcome.Unchanged);
    }

    [Fact]
    public void A_plan_change_scheduled_at_the_provider_is_scheduled_with_its_seats()
    {
        var subscription = new Subscription("org-1", _basic.Id, _basicPrice.Id, PaymentProviders.Polar);
        subscription.Activate(Start, Start.AddMonths(1));
        var report = Report("prod_basic", null) with { PendingChange = new ProviderPendingChange("prod_team", 3, false, Start.AddMonths(1)) };

        ProviderPlanSync.ApplyPending(subscription, _teamPrice, report, ProviderSyncMode.Event).Should().Be(ProviderSyncOutcome.Changed);

        subscription.PriceId.Should().Be(_basicPrice.Id);
        subscription.PendingPriceId.Should().Be(_teamPrice.Id);
        subscription.PendingQuantity.Should().Be(3);
        ProviderPlanSync.ApplyPending(subscription, _teamPrice, report, ProviderSyncMode.Event).Should().Be(ProviderSyncOutcome.Unchanged);
    }

    [Fact]
    public void A_pending_change_is_drift_on_a_reconciliation_and_ignored_while_it_waits_for_payment_or_names_an_unlinked_price()
    {
        var subscription = new Subscription("org-1", _team.Id, _teamPrice.Id, PaymentProviders.Polar);
        subscription.ChangeQuantity(5);
        var scheduled = Report("prod_team", 5) with { PendingChange = new ProviderPendingChange(null, 4, false, null) };
        var unpaid = Report("prod_team", 5) with { PendingChange = new ProviderPendingChange(null, 8, true, null) };
        var unlinked = Report("prod_team", 5) with { PendingChange = new ProviderPendingChange("prod_unknown", 2, false, null) };

        ProviderPlanSync.ApplyPending(subscription, null, scheduled, ProviderSyncMode.Reconciliation).Should().Be(ProviderSyncOutcome.Drift);
        ProviderPlanSync.ApplyPending(subscription, null, unpaid, ProviderSyncMode.Event).Should().Be(ProviderSyncOutcome.Unchanged);
        ProviderPlanSync.ApplyPending(subscription, null, unlinked, ProviderSyncMode.Event).Should().Be(ProviderSyncOutcome.Unchanged);

        subscription.PendingQuantity.Should().BeNull();
        subscription.PendingPriceId.Should().BeNull();
    }

    [Fact]
    public void Holds_the_units_the_provider_bills_even_beyond_the_prices_most()
    {
        var capped = Linked(
            Price.CreatePerUnit(_team.Id, "USD", BillingInterval.Monthly, 0m, new PriceUnitTerms(5m, 0, 1, 10, null, [])).Value!,
            "prod_capped");
        var subscription = new Subscription("org-1", _basic.Id, _basicPrice.Id);
        subscription.Activate(Start, Start.AddMonths(1)).Should().BeNull();

        ProviderPlanSync.Apply(subscription, capped, Report("prod_capped", 12), ProviderSyncMode.Event).Should().Be(ProviderSyncOutcome.Changed);
        (subscription.PriceId, subscription.Quantity).Should().Be((capped.Id, 12));

        ProviderPlanSync.Apply(subscription, capped, Report("prod_capped", 12), ProviderSyncMode.Event).Should().Be(ProviderSyncOutcome.Unchanged);
        ProviderPlanSync.Apply(subscription, capped, Report("prod_capped", 14), ProviderSyncMode.Reconciliation).Should().Be(ProviderSyncOutcome.Drift);
        subscription.Quantity.Should().Be(12);
    }

    private static Price Linked(Price price, string providerPriceId)
    {
        price.SetProviderPriceIds(new Dictionary<string, string> { [PaymentProviders.Polar] = providerPriceId }).Should().BeNull();
        return price;
    }

    private static ProviderSubscriptionState Report(string productId, int? seats) =>
        new("sub_1", "cus_1", "org-1", null, productId, ProviderStatus.Active, false, false, Start, Start.AddMonths(1), Start)
        {
            Quantity = seats,
        };
}
