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
        Subscription subscription, Plan plan, Price price, DateTime issuedAt, int dueDays, decimal creditBalance = 0m) =>
        InvoiceFirstPeriod(subscription, plan, price, issuedAt, new FirstPeriodOptions(dueDays) { CreditBalance = creditBalance });

    /// <summary>
    /// The invoice for a subscription's first paid period, from <paramref name="issuedAt"/>, as
    /// <paramref name="options"/> say: for a subscription that is Incomplete, Trialing, in Grace or Locked.
    /// </summary>
    /// <param name="subscription">The subscription billed; an introductory period is counted on it.</param>
    /// <param name="plan">Its plan, for the line's name and the money-back window.</param>
    /// <param name="price">The price billed: the subscription's.</param>
    /// <param name="issuedAt">When the invoice is issued: the period starts here.</param>
    /// <param name="options">The due days, the account credit and the line texts.</param>
    /// <returns>The open, unnumbered invoice, or the refusal.</returns>
    public static Result<Invoice> InvoiceFirstPeriod(
        Subscription subscription, Plan plan, Price price, DateTime issuedAt, FirstPeriodOptions options)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(options);
        if (subscription.State is SubscriptionState.Active or SubscriptionState.PastDue)
        {
            return Result.Failure<Invoice>(SubscriptionError.Conflict($"Subscription {subscription.Id} is already running; renew it instead."));
        }

        if (options.DueDays < 0)
        {
            return Result.Failure<Invoice>(SubscriptionError.Validation("Due days cannot be negative.", nameof(options.DueDays)));
        }

        return InvoiceFor(
            subscription, plan, price, issuedAt, BillingPeriods.End(issuedAt, price.Interval), issuedAt, issuedAt.AddDays(options.DueDays), options.CreditBalance, options.Texts, []);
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
        Subscription subscription, Plan plan, Price price, DateTime issuedAt, int dueDays, decimal creditBalance = 0m) =>
        Renew(subscription, plan, price, issuedAt, new RenewalOptions(dueDays) { CreditBalance = creditBalance });

    /// <summary>
    /// Renews an Active subscription to its next period and issues that period's invoice. A scheduled price or quantity
    /// change applies first. With <see cref="RenewalMode.AtOnce"/> the period starts now on the open invoice; with
    /// <see cref="RenewalMode.WhenPaid"/> (issued at or after the period's end) the subscription goes past due and the
    /// period starts when <see cref="RecordPayment"/> records the payment. A renewal that totals zero starts at once in
    /// either mode.
    /// </summary>
    /// <param name="subscription">The Active, non-canceling subscription.</param>
    /// <param name="plan">Its plan.</param>
    /// <param name="price">The price the next period bills: the scheduled one if any (<see cref="BillingCycle.RenewalBasis"/>), else the current one.</param>
    /// <param name="issuedAt">When the invoice is issued.</param>
    /// <param name="options">The due days, what they count from, the mode and the account credit.</param>
    /// <returns>The open, unnumbered invoice, or the refusal (and the subscription unchanged).</returns>
    public static Result<Invoice> Renew(Subscription subscription, Plan plan, Price price, DateTime issuedAt, RenewalOptions options)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(price);
        ArgumentNullException.ThrowIfNull(options);
        if (subscription.State != SubscriptionState.Active || subscription.CancelAtPeriodEnd)
        {
            return Result.Failure<Invoice>(SubscriptionError.Conflict($"Subscription {subscription.Id} is not an Active subscription that renews."));
        }

        if (options.DueDays < 0)
        {
            return Result.Failure<Invoice>(SubscriptionError.Validation("Due days cannot be negative.", nameof(options.DueDays)));
        }

        if (options.Mode == RenewalMode.WhenPaid && issuedAt < subscription.PeriodEnd)
        {
            return Result.Failure<Invoice>(SubscriptionError.Validation(
                "A renewal that starts when paid is issued at or after the period's end.", nameof(issuedAt)));
        }

        var start = subscription.PeriodEnd;
        var end = BillingCycle.NextPeriodEnd(subscription, price.Interval);
        var dueAt = (options.DueFrom == RenewalDueFrom.PeriodStart ? start : issuedAt).AddDays(options.DueDays);
        var invoice = InvoiceFor(subscription, plan, price, start, end, issuedAt, dueAt, options.CreditBalance, options.Texts, options.ExtraLines);
        if (!invoice.IsSuccess)
        {
            return invoice;
        }

        if (subscription.PendingPriceId == price.Id)
        {
            // The move grants a never-held plan's introductory terms; this invoice billed their first period.
            if (subscription.ChangePlan(price.PlanId, price, subscription.PendingQuantity ?? subscription.Quantity))
            {
                subscription.UseIntroPeriod();
            }
        }
        else
        {
            subscription.ApplyPendingQuantity();
        }

        var refused = options.Mode == RenewalMode.WhenPaid && invoice.Value!.Total > 0m
            ? subscription.MarkPastDue()
            : subscription.Renew(end);
        return refused is null ? invoice : Result.Failure<Invoice>(refused);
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
        decimal? paidForCurrentPeriod = null) =>
        InvoiceUpgrade(
            subscription,
            plan,
            currentPrice,
            targetPrice,
            quantity,
            at,
            new UpgradeInvoiceOptions(dueDays)
            {
                CurrentPeriodUnpaid = currentPeriodUnpaid,
                CreditBalance = creditBalance,
                PaidForCurrentPeriod = paidForCurrentPeriod,
            });

    /// <summary>
    /// The invoice for an immediate upgrade of a running subscription to <paramref name="targetPrice"/>: a new period
    /// starts at <paramref name="at"/>, at the target's introductory price when the subscriber is eligible for its plan,
    /// less the unused time of the paid period it replaces (worked out here, or as given in
    /// <see cref="UpgradeInvoiceOptions.UnusedTimeCredit"/>) and then account credit. Nothing changes until it is paid
    /// with <see cref="RecordUpgradePayment"/> (or, at zero, settled with <see cref="CompleteUpgrade"/>).
    /// </summary>
    /// <param name="subscription">The Active or PastDue subscription upgrading.</param>
    /// <param name="plan">The plan of <paramref name="targetPrice"/>, for the line's name and the money-back window.</param>
    /// <param name="currentPrice">The current price, in the target's currency; null on a free or contract plan.</param>
    /// <param name="targetPrice">The price chosen.</param>
    /// <param name="quantity">The units chosen on a per-unit price.</param>
    /// <param name="at">When the upgrade is asked for: the new period starts here.</param>
    /// <param name="options">The due days, the credits and what the current period was paid.</param>
    /// <returns>The invoice and the excess credit, or the refusal (and nothing changed).</returns>
    public static Result<UpgradeInvoice> InvoiceUpgrade(
        Subscription subscription,
        Plan plan,
        Price? currentPrice,
        Price targetPrice,
        int? quantity,
        DateTime at,
        UpgradeInvoiceOptions options)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(targetPrice);
        ArgumentNullException.ThrowIfNull(options);
        if (subscription.State is not (SubscriptionState.Active or SubscriptionState.PastDue or SubscriptionState.Grace))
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

        if (options.DueDays < 0)
        {
            return Result.Failure<UpgradeInvoice>(SubscriptionError.Validation("Due days cannot be negative.", nameof(options.DueDays)));
        }

        if (options.UnusedTimeCredit is < 0m)
        {
            return Result.Failure<UpgradeInvoice>(SubscriptionError.Validation("Unused-time credit cannot be negative.", nameof(options.UnusedTimeCredit)));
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
        var full = targetPrice.AmountFor(units);

        // The plan's introductory price, as the completed upgrade grants it: its first period is this invoice's.
        var intro = targetPrice.HasIntro && targetPrice.PlanId != subscription.PlanId && subscription.IsIntroEligible(targetPrice.PlanId);
        var amount = intro ? full - targetPrice.Amount + targetPrice.IntroAmount!.Value : full;
        var unusedTime = options.UnusedTimeCredit
            ?? (PlanChangePolicy.EarnsCredit(subscription, BillingMode.Subscription, currentPrice, targetPrice, options.CurrentPeriodUnpaid)
                ? PaidUnusedTime(subscription, currentPrice!, targetPrice.Currency, at, options)
                : 0m);
        var charge = InvoiceCharge.Compose(amount, unusedTime, options.CreditBalance);

        List<InvoiceLine> lines =
        [
            new(InvoiceLineKind.Charge, options.Texts.Charge(plan, targetPrice, units), units ?? 1, Math.Round(full / (units ?? 1), 4), amount)
            {
                DiscountAmount = intro ? full - amount : 0m,
                DiscountLabel = intro ? options.Texts.IntroductoryPrice : null,
                IntroPeriod = intro ? 1 : null,
                IntroPeriods = intro ? targetPrice.IntroPeriods : null,
            },
        ];
        if (charge.UnusedTimeApplied > 0m)
        {
            lines.Add(new InvoiceLine(InvoiceLineKind.UnusedTimeCredit, options.Texts.UnusedTimeCredit, 1, -charge.UnusedTimeApplied, -charge.UnusedTimeApplied));
        }

        if (charge.AccountCredit > 0m)
        {
            lines.Add(new InvoiceLine(InvoiceLineKind.AccountCredit, options.Texts.AccountCredit, 1, -charge.AccountCredit, -charge.AccountCredit));
        }

        var invoice = Invoice.Issue(
            subscription.SubscriberId,
            subscription.Id,
            targetPrice.Currency,
            lines,
            at,
            at.AddDays(options.DueDays),
            at,
            BillingPeriods.End(at, targetPrice.Interval),
            plan.MoneyBackDays);
        return invoice.IsSuccess
            ? Result.Success(new UpgradeInvoice(invoice.Value!, charge.Excess))
            : Result.Failure<UpgradeInvoice>(invoice.Error!);
    }

    /// <summary>
    /// Records a payment by hand for an upgrade invoice from <c>InvoiceUpgrade</c>, then completes the upgrade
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

        // The upgrade invoice billed the first introductory period: count it.
        if (invoice.Lines.Any(line => line.IntroPeriod is not null) && subscription.IntroAppliesTo(targetPrice))
        {
            subscription.UseIntroPeriod();
        }

        return SubscriptionLifecycle.PayUpgrade(subscription, invoice.PeriodStart, invoice.PeriodEnd) ?? invoice.MarkPaid(paidAt);
    }

    /// <summary>
    /// The invoice for units added to a running per-unit subscription mid-period: the difference between the full
    /// amounts at the new and the current units, for the time left in the period (no introductory price), then account
    /// credit. The billing cycle stays as it is. The units are held at once with
    /// <see cref="AddedUnitsOptions.ApplyAtIssue"/>, else when <see cref="RecordAddedUnitsPayment"/> (or, at zero,
    /// <see cref="CompleteAddedUnits"/>) completes it. The overdue clock does not follow this invoice.
    /// </summary>
    /// <param name="subscription">The Active subscription on <paramref name="price"/>.</param>
    /// <param name="plan">Its plan, for the line's name and the money-back window.</param>
    /// <param name="price">Its current per-unit price.</param>
    /// <param name="quantity">The units held from now: more than the current ones.</param>
    /// <param name="at">When the units are added: the charge runs from here to the period's end.</param>
    /// <param name="options">The due days, when the units are held, and the account credit.</param>
    /// <returns>The open, unnumbered invoice, or the refusal (and nothing changed).</returns>
    public static Result<Invoice> InvoiceAddedUnits(
        Subscription subscription, Plan plan, Price price, int quantity, DateTime at, AddedUnitsOptions options)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(price);
        ArgumentNullException.ThrowIfNull(options);
        if (subscription.State != SubscriptionState.Active)
        {
            return Result.Failure<Invoice>(SubscriptionError.Conflict($"Subscription {subscription.Id} is not Active."));
        }

        if (price.Id != subscription.PriceId || !price.IsPerUnit || price.PlanId != plan.Id)
        {
            return Result.Failure<Invoice>(SubscriptionError.Validation("Units are added on the subscription's own per-unit price.", nameof(price)));
        }

        var current = subscription.Quantity ?? price.DefaultQuantity ?? 1;
        if (quantity <= current)
        {
            return Result.Failure<Invoice>(SubscriptionError.Validation(
                "Added units are more than the current ones; schedule fewer units for the renewal instead.", nameof(quantity)));
        }

        if ((price.CheckQuantity(quantity)
            ?? (options.DueDays < 0 ? SubscriptionError.Validation("Due days cannot be negative.", nameof(options.DueDays)) : null)
            ?? (at < subscription.PeriodStart || at >= subscription.PeriodEnd
                ? SubscriptionError.Validation("Units are added within the current period.", nameof(at))
                : null)) is { } refused)
        {
            return Result.Failure<Invoice>(refused);
        }

        var added = quantity - current;
        var amount = Proration.UnusedTimeCredit(
            price.AmountFor(quantity) - price.AmountFor(current), price.Currency, subscription.PeriodStart, subscription.PeriodEnd, at);
        var charge = InvoiceCharge.Compose(amount, 0m, options.CreditBalance);
        List<InvoiceLine> lines =
        [
            new(InvoiceLineKind.Charge, options.Texts.AddedUnits(plan, price, added), added, Math.Round(amount / added, 4), amount),
        ];
        if (charge.AccountCredit > 0m)
        {
            lines.Add(new InvoiceLine(InvoiceLineKind.AccountCredit, options.Texts.AccountCredit, 1, -charge.AccountCredit, -charge.AccountCredit));
        }

        var invoice = Invoice.Issue(
            subscription.SubscriberId,
            subscription.Id,
            price.Currency,
            lines,
            at,
            at.AddDays(options.DueDays),
            at,
            subscription.PeriodEnd,
            plan.MoneyBackDays);
        if (invoice.IsSuccess && options.ApplyAtIssue)
        {
            subscription.ChangeQuantity(quantity);
        }

        return invoice;
    }

    /// <summary>
    /// Records a payment by hand for an added-units invoice from <see cref="InvoiceAddedUnits"/>, then completes it
    /// (<see cref="CompleteAddedUnits"/>). Partial payments are refused.
    /// </summary>
    /// <param name="subscription">The subscription the units are added to.</param>
    /// <param name="invoice">The open added-units invoice.</param>
    /// <param name="quantity">The units the invoice bills up to.</param>
    /// <param name="amount">The amount received; at least the invoice total.</param>
    /// <param name="method">How it was paid.</param>
    /// <param name="reference">The transfer or receipt reference.</param>
    /// <param name="receivedAt">When it was received (UTC).</param>
    /// <returns>The payment to save, or the refusal (and nothing changed).</returns>
    public static Result<Payment> RecordAddedUnitsPayment(
        Subscription subscription, Invoice invoice, int quantity, decimal amount, string method, string reference, DateTime receivedAt)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(invoice);
        if (CheckPayment(subscription, invoice, amount) is { } refused)
        {
            return Result.Failure<Payment>(refused);
        }

        var payment = Payment.Record(invoice, PaymentProviders.Manual, method, amount, reference, receivedAt);
        if (!payment.IsSuccess)
        {
            return payment;
        }

        return CompleteAddedUnits(subscription, invoice, quantity, receivedAt) is { } notMoved
            ? Result.Failure<Payment>(notMoved)
            : payment;
    }

    /// <summary>
    /// Completes an added-units invoice once it is paid (or totals zero): holds <paramref name="quantity"/> units, unless
    /// they were held at issue, and marks the invoice paid. The billing cycle stays as it is.
    /// </summary>
    /// <param name="subscription">The subscription the units are added to.</param>
    /// <param name="invoice">The open added-units invoice.</param>
    /// <param name="quantity">The units the invoice bills up to.</param>
    /// <param name="paidAt">When it was paid or settled (UTC).</param>
    /// <returns>Null on success, else the refusal (and nothing changed).</returns>
    public static SubscriptionError? CompleteAddedUnits(Subscription subscription, Invoice invoice, int quantity, DateTime paidAt)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(invoice);
        if (CheckPayment(subscription, invoice, invoice.Total) is { } refused)
        {
            return refused;
        }

        if (subscription.State is not (SubscriptionState.Active or SubscriptionState.PastDue or SubscriptionState.Grace))
        {
            return SubscriptionError.Conflict($"Subscription {subscription.Id} is not running.");
        }

        if ((subscription.Quantity ?? 0) < quantity && subscription.ChangeQuantity(quantity) is { } notChanged)
        {
            return notChanged;
        }

        return invoice.MarkPaid(paidAt);
    }

    private static SubscriptionError? CheckUpgrade(Subscription subscription, Invoice invoice, Price targetPrice)
    {
        if (subscription.State is not (SubscriptionState.Active or SubscriptionState.PastDue or SubscriptionState.Grace))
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

    // The unused time of what the current period was paid: its invoice, and with an amount given, each paid invoice for
    // units added since, over its own dates.
    private static decimal PaidUnusedTime(Subscription subscription, Price currentPrice, string currency, DateTime at, UpgradeInvoiceOptions options)
    {
        if (options.PaidForCurrentPeriod is not { } paid)
        {
            return Proration.UnusedTimeCredit(
                currentPrice.AmountFor(subscription.Quantity), currency, subscription.PeriodStart, subscription.PeriodEnd, at);
        }

        var added = options.AddedUnitsInvoices
            .Where(invoice => invoice.SubscriptionId == subscription.Id && invoice.Status == InvoiceStatus.Paid
                && BillingPeriods.IsSameBoundary(invoice.PeriodEnd, subscription.PeriodEnd))
            .Sum(invoice => Proration.UnusedTimeCredit(
                invoice.Lines.Where(line => line.Kind == InvoiceLineKind.Charge).Sum(line => line.Amount),
                currency,
                invoice.PeriodStart,
                invoice.PeriodEnd,
                at));
        return Proration.UnusedTimeCredit(paid, currency, subscription.PeriodStart, subscription.PeriodEnd, at) + added;
    }

    private static Result<Invoice> InvoiceFor(
        Subscription subscription,
        Plan plan,
        Price price,
        DateTime start,
        DateTime end,
        DateTime issuedAt,
        DateTime dueAt,
        decimal creditBalance,
        InvoiceTexts texts,
        IReadOnlyList<InvoiceLine> extraLines)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(price);
        if (price.IsOneOff)
        {
            return Result.Failure<Invoice>(SubscriptionError.Validation("A one-off price does not bill a subscription.", nameof(price)));
        }

        if (extraLines.FirstOrDefault(line => line.Kind is InvoiceLineKind.UnusedTimeCredit or InvoiceLineKind.AccountCredit) is { } owned)
        {
            return Result.Failure<Invoice>(SubscriptionError.Validation(
                $"A {owned.Kind} line is worked out here; pass the credit balance instead.", nameof(RenewalOptions.ExtraLines)));
        }

        // The same terms a renewal notice quotes, including the first introductory period of a scheduled move.
        var quote = BillingCycle.QuoteRenewal(subscription, price);
        var units = quote.Units;
        var intro = quote.IntroPeriod is not null;
        var amount = quote.Amount;
        var charge = InvoiceCharge.Compose(Math.Max(0m, amount + extraLines.Sum(line => line.Amount)), 0m, creditBalance);

        List<InvoiceLine> lines =
        [
            new(InvoiceLineKind.Charge, texts.Charge(plan, price, units), units ?? 1, Math.Round(quote.FullAmount / (units ?? 1), 4), amount)
            {
                DiscountAmount = quote.DiscountAmount,
                DiscountLabel = intro ? texts.IntroductoryPrice : null,
                IntroPeriod = quote.IntroPeriod,
                IntroPeriods = quote.IntroPeriods,
            },
            .. extraLines,
        ];
        if (charge.AccountCredit > 0m)
        {
            lines.Add(new InvoiceLine(InvoiceLineKind.AccountCredit, texts.AccountCredit, 1, -charge.AccountCredit, -charge.AccountCredit));
        }

        var invoice = Invoice.Issue(
            subscription.SubscriberId, subscription.Id, price.Currency, lines, issuedAt, dueAt, start, end, plan.MoneyBackDays);

        // A scheduled move counts its first introductory period once the move has granted the terms (see Renew).
        if (invoice.IsSuccess && intro && !BillingCycle.GrantsIntroAtRenewal(subscription, price))
        {
            subscription.UseIntroPeriod();
        }

        return invoice;
    }
}
