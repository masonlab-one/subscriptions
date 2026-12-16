using MasonLab.Subscriptions.Application.Billing.Models;
using MasonLab.Subscriptions.Application.Billing.Services;
using MasonLab.Subscriptions.Application.Invoices.Models;
using MasonLab.Subscriptions.Application.Lifecycle.Services;
using MasonLab.Subscriptions.Application.Plans.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Invoices.Services;

/// <summary>
/// Billing by hand: you issue invoices, the subscriber pays by bank transfer, wallet or cash, and an operator records the
/// payment. A renewal keeps access running on an open invoice; the overdue clock (<see cref="BillingDials.ManualOverdueDays"/>)
/// moves an unpaid one to past due, then grace, then the lock.
/// </summary>
public static class ManualBilling
{
    /// <summary>
    /// The invoice for a subscription's first paid period, from <paramref name="issuedAt"/>: for a subscription that is
    /// Incomplete, Trialing, in Grace or Locked. Paying it with <see cref="RecordPayment"/> starts the cycle.
    /// </summary>
    /// <param name="subscription">The subscription billed; an introductory period is counted on it.</param>
    /// <param name="plan">Its plan, for the line's name and the money-back window.</param>
    /// <param name="price">The price billed: the subscription's.</param>
    /// <param name="issuedAt">When the invoice is issued: the period starts here.</param>
    /// <param name="dueDays">Days until it falls due.</param>
    /// <param name="creditBalance">The subscriber's account credit to apply, in major units.</param>
    /// <returns>The open, unnumbered invoice, or the refusal.</returns>
    public static Result<Invoice> InvoiceFirstPeriod(
        Subscription subscription, Plan plan, Price price, DateTime issuedAt, int dueDays, decimal creditBalance = 0m)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        if (subscription.State is SubscriptionState.Active or SubscriptionState.PastDue)
        {
            return Result.Failure<Invoice>(SubscriptionError.Conflict($"Subscription {subscription.Id} is already running; renew it instead."));
        }

        return InvoiceFor(subscription, plan, price, issuedAt, BillingPeriods.End(issuedAt, price.Interval), issuedAt, dueDays, creditBalance);
    }

    /// <summary>
    /// Renews an Active subscription to its next period and issues that period's invoice, due
    /// <paramref name="dueDays"/> after <paramref name="issuedAt"/>. A scheduled price or quantity change applies first.
    /// </summary>
    /// <param name="subscription">The Active, non-canceling subscription.</param>
    /// <param name="plan">Its plan.</param>
    /// <param name="price">The price the next period bills: the scheduled one if any (<see cref="BillingCycle.RenewalBasis"/>), else the current one.</param>
    /// <param name="issuedAt">When the invoice is issued.</param>
    /// <param name="dueDays">Days until it falls due.</param>
    /// <param name="creditBalance">The subscriber's account credit to apply, in major units.</param>
    /// <returns>The open, unnumbered invoice, or the refusal (and the subscription unchanged).</returns>
    public static Result<Invoice> Renew(
        Subscription subscription, Plan plan, Price price, DateTime issuedAt, int dueDays, decimal creditBalance = 0m)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(price);
        if (subscription.State != SubscriptionState.Active || subscription.CancelAtPeriodEnd)
        {
            return Result.Failure<Invoice>(SubscriptionError.Conflict($"Subscription {subscription.Id} is not an Active subscription that renews."));
        }

        var start = subscription.PeriodEnd;
        var end = BillingCycle.NextPeriodEnd(subscription, price.Interval);
        var invoice = InvoiceFor(subscription, plan, price, start, end, issuedAt, dueDays, creditBalance);
        if (!invoice.IsSuccess)
        {
            return invoice;
        }

        if (subscription.PendingPriceId == price.Id)
        {
            subscription.ChangePlan(price.PlanId, price, subscription.PendingQuantity ?? subscription.Quantity);
        }
        else
        {
            subscription.ApplyPendingQuantity();
        }

        return subscription.Renew(end) is { } refused ? Result.Failure<Invoice>(refused) : invoice;
    }

    /// <summary>
    /// Records a payment by hand against an open invoice of <paramref name="subscription"/>, marks it paid and moves the
    /// subscription: a first period starts it, a renewal invoice recovers a past-due one. Partial payments are refused.
    /// </summary>
    /// <param name="subscription">The subscription the invoice bills.</param>
    /// <param name="invoice">The open invoice paid.</param>
    /// <param name="amount">The amount received; at least the invoice total.</param>
    /// <param name="method">How it was paid (bank transfer, cash, wallet).</param>
    /// <param name="reference">The transfer or receipt reference.</param>
    /// <param name="receivedAt">When it was received (UTC).</param>
    /// <returns>The payment to save, or the refusal (and nothing changed).</returns>
    public static Result<Payment> RecordPayment(
        Subscription subscription, Invoice invoice, decimal amount, string method, string reference, DateTime receivedAt)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(invoice);
        var refused = CheckPayment(subscription, invoice, amount);
        if (refused is not null)
        {
            return Result.Failure<Payment>(refused);
        }

        var payment = Payment.Record(invoice, PaymentProviders.Manual, method, amount, reference, receivedAt);
        if (!payment.IsSuccess)
        {
            return payment;
        }

        if (SubscriptionLifecycle.Pay(subscription, invoice.PeriodStart, invoice.PeriodEnd) is { } notMoved)
        {
            return Result.Failure<Payment>(notMoved);
        }

        invoice.MarkPaid(receivedAt);
        return payment;
    }

    /// <summary>
    /// Settles an open invoice of <paramref name="subscription"/> whose total is zero (account credit or an introductory
    /// price covered it), with no payment to record: marks it paid and moves the subscription as a payment would.
    /// </summary>
    /// <param name="subscription">The subscription the invoice bills.</param>
    /// <param name="invoice">The open invoice, totalling zero.</param>
    /// <param name="settledAt">When it is settled (UTC).</param>
    /// <returns>Null on success, else the refusal (and nothing changed).</returns>
    public static SubscriptionError? SettleZeroTotal(Subscription subscription, Invoice invoice, DateTime settledAt)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(invoice);
        if (CheckPayment(subscription, invoice, 0m) is { } refused)
        {
            return refused;
        }

        if (invoice.Total != 0m)
        {
            return SubscriptionError.Validation($"Invoice {invoice.Number ?? invoice.Id.ToString()} totals {invoice.Total}; record a payment for it.", nameof(invoice));
        }

        if (SubscriptionLifecycle.Pay(subscription, invoice.PeriodStart, invoice.PeriodEnd) is { } notMoved)
        {
            return notMoved;
        }

        return invoice.MarkPaid(settledAt);
    }

    /// <summary>
    /// The invoice for an immediate upgrade of a running subscription to <paramref name="targetPrice"/>: a new period
    /// starts at <paramref name="at"/>, less the unused time of the paid period it replaces (see
    /// <see cref="PlanChangePolicy.EarnsCredit"/>) and then account credit. Nothing changes until it is paid with
    /// <see cref="RecordUpgradePayment"/> (or, at zero, settled with <see cref="CompleteUpgrade"/>).
    /// </summary>
    /// <param name="subscription">The Active or PastDue subscription upgrading.</param>
    /// <param name="plan">The plan of <paramref name="targetPrice"/>, for the line's name and the money-back window.</param>
    /// <param name="currentPrice">The current price, in the target's currency; null on a free or contract plan.</param>
    /// <param name="targetPrice">The price chosen.</param>
    /// <param name="quantity">The units chosen on a per-unit price.</param>
    /// <param name="at">When the upgrade is asked for: the new period starts here.</param>
    /// <param name="dueDays">Days until the invoice falls due.</param>
    /// <param name="currentPeriodUnpaid">True when the current period's invoice is still open: it earns no credit.</param>
    /// <param name="creditBalance">The subscriber's account credit to apply, in major units.</param>
    /// <param name="paidForCurrentPeriod">What the current period was paid, when it differs from the current price (an introductory price).</param>
    /// <returns>The invoice and the excess credit, or the refusal (and nothing changed).</returns>
    public static Result<UpgradeInvoice> InvoiceUpgrade(
        Subscription subscription,
        Plan plan,
        Price? currentPrice,
        Price targetPrice,
        int? quantity,
        DateTime at,
        int dueDays,
        bool currentPeriodUnpaid = false,
        decimal creditBalance = 0m,
        decimal? paidForCurrentPeriod = null)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(targetPrice);
        if (subscription.State is not (SubscriptionState.Active or SubscriptionState.PastDue))
        {
            return Result.Failure<UpgradeInvoice>(SubscriptionError.Conflict($"Subscription {subscription.Id} is not running; change its plan directly."));
        }

        if (targetPrice.PlanId != plan.Id)
        {
            return Result.Failure<UpgradeInvoice>(SubscriptionError.Validation("The price belongs to another plan.", nameof(targetPrice)));
        }

        if (targetPrice.IsOneOff)
        {
            return Result.Failure<UpgradeInvoice>(SubscriptionError.Validation("A one-off price does not bill a subscription.", nameof(targetPrice)));
        }

        if (dueDays < 0)
        {
            return Result.Failure<UpgradeInvoice>(SubscriptionError.Validation("Due days cannot be negative.", nameof(dueDays)));
        }

        var decision = PlanChangePolicy.Decide(subscription, currentPrice, targetPrice, immediate: true, quantity);
        if (!decision.IsSuccess)
        {
            return Result.Failure<UpgradeInvoice>(decision.Error!);
        }

        if (decision.Value != PlanChangeOutcome.AwaitingPayment)
        {
            return Result.Failure<UpgradeInvoice>(SubscriptionError.Conflict("That change needs no payment; apply or schedule it instead."));
        }

        var units = targetPrice.IsPerUnit ? quantity ?? targetPrice.DefaultQuantity : null;
        var amount = targetPrice.AmountFor(units);
        var unusedTime = PlanChangePolicy.EarnsCredit(subscription, BillingMode.Subscription, currentPrice, targetPrice, currentPeriodUnpaid)
            ? Proration.UnusedTimeCredit(
                paidForCurrentPeriod ?? currentPrice!.AmountFor(subscription.Quantity),
                targetPrice.Currency,
                subscription.PeriodStart,
                subscription.PeriodEnd,
                at)
            : 0m;
        var charge = InvoiceCharge.Compose(amount, unusedTime, creditBalance);

        List<InvoiceLine> lines =
        [
            new(InvoiceLineKind.Charge, $"{plan.Name} ({targetPrice.Interval})", units ?? 1, Math.Round(amount / (units ?? 1), 4), amount),
        ];
        if (charge.UnusedTimeApplied > 0m)
        {
            lines.Add(new InvoiceLine(InvoiceLineKind.UnusedTimeCredit, "Unused time on the previous plan", 1, -charge.UnusedTimeApplied, -charge.UnusedTimeApplied));
        }

        if (charge.AccountCredit > 0m)
        {
            lines.Add(new InvoiceLine(InvoiceLineKind.AccountCredit, "Account credit", 1, -charge.AccountCredit, -charge.AccountCredit));
        }

        var invoice = Invoice.Issue(
            subscription.SubscriberId,
            subscription.Id,
            targetPrice.Currency,
            lines,
            at,
            at.AddDays(dueDays),
            at,
            BillingPeriods.End(at, targetPrice.Interval),
            plan.MoneyBackDays);
        return invoice.IsSuccess
            ? Result.Success(new UpgradeInvoice(invoice.Value!, charge.Excess))
            : Result.Failure<UpgradeInvoice>(invoice.Error!);
    }

    /// <summary>
    /// Records a payment by hand for an upgrade invoice from <see cref="InvoiceUpgrade"/>, then completes the upgrade
    /// (<see cref="CompleteUpgrade"/>). Partial payments are refused.
    /// </summary>
    /// <param name="subscription">The subscription upgrading.</param>
    /// <param name="invoice">The open upgrade invoice.</param>
    /// <param name="targetPrice">The price the invoice bills.</param>
    /// <param name="quantity">The units the invoice bills on a per-unit price.</param>
    /// <param name="amount">The amount received; at least the invoice total.</param>
    /// <param name="method">How it was paid.</param>
    /// <param name="reference">The transfer or receipt reference.</param>
    /// <param name="receivedAt">When it was received (UTC).</param>
    /// <returns>The payment to save, or the refusal (and nothing changed).</returns>
    public static Result<Payment> RecordUpgradePayment(
        Subscription subscription,
        Invoice invoice,
        Price targetPrice,
        int? quantity,
        decimal amount,
        string method,
        string reference,
        DateTime receivedAt)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(targetPrice);
        if ((CheckPayment(subscription, invoice, amount) ?? CheckUpgrade(subscription, invoice, targetPrice)) is { } refused)
        {
            return Result.Failure<Payment>(refused);
        }

        var payment = Payment.Record(invoice, PaymentProviders.Manual, method, amount, reference, receivedAt);
        if (!payment.IsSuccess)
        {
            return payment;
        }

        return CompleteUpgrade(subscription, invoice, targetPrice, quantity, receivedAt) is { } notMoved
            ? Result.Failure<Payment>(notMoved)
            : payment;
    }

    /// <summary>
    /// Completes an upgrade once its invoice is paid (or totals zero): moves the subscription to
    /// <paramref name="targetPrice"/>, restarts its cycle on the invoice's period and marks the invoice paid.
    /// </summary>
    /// <param name="subscription">The subscription upgrading.</param>
    /// <param name="invoice">The open upgrade invoice.</param>
    /// <param name="targetPrice">The price the invoice bills.</param>
    /// <param name="quantity">The units the invoice bills on a per-unit price.</param>
    /// <param name="paidAt">When it was paid or settled (UTC).</param>
    /// <returns>Null on success, else the refusal (and nothing changed).</returns>
    public static SubscriptionError? CompleteUpgrade(Subscription subscription, Invoice invoice, Price targetPrice, int? quantity, DateTime paidAt)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(targetPrice);
        if ((CheckPayment(subscription, invoice, invoice.Total) ?? CheckUpgrade(subscription, invoice, targetPrice)) is { } refused)
        {
            return refused;
        }

        subscription.ChangePlan(targetPrice.PlanId, targetPrice, quantity);
        return SubscriptionLifecycle.PayUpgrade(subscription, invoice.PeriodStart, invoice.PeriodEnd) ?? invoice.MarkPaid(paidAt);
    }

    private static SubscriptionError? CheckUpgrade(Subscription subscription, Invoice invoice, Price targetPrice)
    {
        if (subscription.State is not (SubscriptionState.Active or SubscriptionState.PastDue))
        {
            return SubscriptionError.Conflict($"Subscription {subscription.Id} is not running.");
        }

        return string.Equals(invoice.Currency, targetPrice.Currency, StringComparison.OrdinalIgnoreCase)
            ? null
            : SubscriptionError.Validation("The invoice is in another currency than the price.", nameof(targetPrice));
    }

    private static SubscriptionError? CheckPayment(Subscription subscription, Invoice invoice, decimal amount)
    {
        if (invoice.SubscriptionId != subscription.Id)
        {
            return SubscriptionError.Validation($"Invoice {invoice.Id} does not bill subscription {subscription.Id}.");
        }

        if (invoice.Status != InvoiceStatus.Open)
        {
            return SubscriptionError.Conflict($"Invoice {invoice.Number ?? invoice.Id.ToString()} is {invoice.Status}, not open.");
        }

        if (amount < invoice.Total)
        {
            return SubscriptionError.Validation("A payment by hand settles the whole invoice.", nameof(amount));
        }

        return null;
    }

    private static Result<Invoice> InvoiceFor(
        Subscription subscription, Plan plan, Price price, DateTime start, DateTime end, DateTime issuedAt, int dueDays, decimal creditBalance)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(price);
        if (price.IsOneOff)
        {
            return Result.Failure<Invoice>(SubscriptionError.Validation("A one-off price does not bill a subscription.", nameof(price)));
        }

        if (dueDays < 0)
        {
            return Result.Failure<Invoice>(SubscriptionError.Validation("Due days cannot be negative.", nameof(dueDays)));
        }

        var units = price.IsPerUnit ? subscription.PendingQuantity ?? subscription.Quantity ?? price.DefaultQuantity : null;
        var full = price.AmountFor(units);
        var intro = subscription.IntroPriceId == price.Id && subscription.HasIntroLeft;
        var amount = intro ? subscription.IntroAmount!.Value : full;
        var charge = InvoiceCharge.Compose(amount, 0m, creditBalance);

        List<InvoiceLine> lines =
        [
            new(InvoiceLineKind.Charge, $"{plan.Name} ({price.Interval})", units ?? 1, Math.Round(amount / (units ?? 1), 4), amount)
            {
                DiscountAmount = intro ? full - amount : 0m,
                DiscountLabel = intro ? "Introductory price" : null,
                IntroPeriod = intro ? subscription.IntroPeriodsUsed + 1 : null,
                IntroPeriods = intro ? subscription.IntroPeriods : null,
            },
        ];
        if (charge.AccountCredit > 0m)
        {
            lines.Add(new InvoiceLine(InvoiceLineKind.AccountCredit, "Account credit", 1, -charge.AccountCredit, -charge.AccountCredit));
        }

        var invoice = Invoice.Issue(
            subscription.SubscriberId, subscription.Id, price.Currency, lines, issuedAt, issuedAt.AddDays(dueDays), start, end, plan.MoneyBackDays);
        if (invoice.IsSuccess && intro)
        {
            subscription.UseIntroPeriod();
        }

        return invoice;
    }
}
