using AwesomeAssertions;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Domain.Events;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Tests;

/// <summary>Every successful transition raises one event; a refused one raises nothing.</summary>
public class DomainEventTests
{
    private static readonly DateTime Now = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime MonthEnd = Now.AddMonths(1);
    private static readonly Guid PlanId = Guid.NewGuid();

    [Fact]
    public void A_trial_then_activation_raise_their_events_in_order()
    {
        var subscription = New();

        subscription.StartTrial(Now, Now.AddDays(14));
        subscription.ExtendTrial(Now.AddDays(21));
        subscription.Activate(Now.AddDays(21), MonthEnd.AddDays(21));

        subscription.DomainEvents.Should().Equal(
            new SubscriptionTrialStarted(subscription.Id, "org:1", Now.AddDays(14)),
            new SubscriptionTrialExtended(subscription.Id, "org:1", Now.AddDays(21)),
            new SubscriptionActivated(subscription.Id, "org:1", SubscriptionState.Trialing, 1));
    }

    [Fact]
    public void Dunning_raises_past_due_grace_lock_and_unlock()
    {
        var subscription = Active();
        var graceEnds = MonthEnd.AddDays(7);

        subscription.MarkPastDue();
        subscription.EnterGrace(graceEnds);
        subscription.Lock(LockReason.GraceEnded);
        subscription.Unlock(Now, MonthEnd);

        subscription.DomainEvents.Should().Equal(
            new SubscriptionPastDue(subscription.Id, "org:1"),
            new SubscriptionGraceEntered(subscription.Id, "org:1", SubscriptionState.PastDue, graceEnds),
            new SubscriptionLocked(subscription.Id, "org:1", SubscriptionState.Grace, LockReason.GraceEnded),
            new SubscriptionUnlocked(subscription.Id, "org:1", 2));
    }

    [Fact]
    public void Recovery_renewal_and_a_restart_raise_their_events()
    {
        var subscription = Active();
        var nextEnd = MonthEnd.AddMonths(1);

        subscription.MarkPastDue();
        subscription.Recover();
        subscription.Renew(nextEnd);
        subscription.RestartCycle(Now.AddDays(3), Now.AddDays(3).AddMonths(1));

        subscription.DomainEvents.Should().Equal(
            new SubscriptionPastDue(subscription.Id, "org:1"),
            new SubscriptionRecovered(subscription.Id, "org:1"),
            new SubscriptionRenewed(subscription.Id, "org:1", 2, MonthEnd, nextEnd),
            new SubscriptionCycleRestarted(subscription.Id, "org:1", 3, Now.AddDays(3), Now.AddDays(3).AddMonths(1)));
    }

    [Fact]
    public void Cancel_undo_and_end_raise_their_events()
    {
        var subscription = Active();

        subscription.Cancel(Now);
        subscription.UndoCancel();
        subscription.End();

        subscription.DomainEvents.Should().Equal(
            new SubscriptionCancelScheduled(subscription.Id, "org:1", MonthEnd),
            new SubscriptionCancelUndone(subscription.Id, "org:1"),
            new SubscriptionEnded(subscription.Id, "org:1", SubscriptionState.Active));
    }

    [Fact]
    public void A_plan_change_raises_one_event_and_staying_put_raises_none()
    {
        var subscription = Active();
        var otherPlan = Guid.NewGuid();

        subscription.ChangePlan(PlanId, null);
        subscription.ChangePlan(otherPlan, null);

        subscription.DomainEvents.Should().Equal(
            new SubscriptionPlanChanged(subscription.Id, "org:1", PlanId, otherPlan, null, null));
    }

    [Fact]
    public void A_refused_transition_raises_nothing()
    {
        var subscription = New();

        subscription.Recover().Should().NotBeNull();
        subscription.Lock(LockReason.GraceEnded).Should().NotBeNull();
        subscription.UndoCancel().Should().NotBeNull();

        subscription.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void Invoices_and_payments_raise_their_events()
    {
        var invoice = Invoice.Issue("org:1", null, "USD", [new InvoiceLine(InvoiceLineKind.Charge, "Pro", 1, 20m, 20m)], Now, Now, Now, MonthEnd).Value!;
        invoice.DomainEvents.Should().BeEmpty();

        invoice.AssignNumber("INV-1");
        invoice.MarkPaid(Now);
        invoice.AssignNumber("INV-2").Should().NotBeNull();

        invoice.DomainEvents.Should().Equal(
            new InvoiceIssued(invoice.Id, "org:1", "INV-1"),
            new InvoicePaid(invoice.Id, "org:1", Now));

        var payment = Payment.Record(invoice, PaymentProviders.Manual, "Bank transfer", 20m, "TT-1", Now).Value!;
        payment.MarkDisputed(Now.AddDays(2));
        payment.ClearDispute();

        payment.DomainEvents.Should().Equal(
            new PaymentRecorded(payment.Id, invoice.Id, "org:1", 20m, "USD"),
            new PaymentDisputed(payment.Id, invoice.Id, "org:1", Now.AddDays(2)),
            new PaymentDisputeCleared(payment.Id, invoice.Id, "org:1"));
    }

    [Fact]
    public void A_voided_invoice_raises_voided()
    {
        var invoice = Invoice.Issue("org:1", null, "USD", [new InvoiceLine(InvoiceLineKind.Charge, "Pro", 1, 20m, 20m)], Now, Now, Now, MonthEnd).Value!;

        invoice.Void();

        invoice.DomainEvents.Should().Equal(new InvoiceVoided(invoice.Id, "org:1"));
    }

    private static Subscription New() => new("org:1", PlanId, null);

    private static Subscription Active()
    {
        var subscription = New();
        subscription.Activate(Now, MonthEnd);
        subscription.ClearDomainEvents();
        return subscription;
    }
}
