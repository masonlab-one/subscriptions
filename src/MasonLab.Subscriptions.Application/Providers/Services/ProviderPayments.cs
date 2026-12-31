using MasonLab.Subscriptions.Application.Invoices.Models;
using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Application.Providers.Services;

/// <summary>
/// Turns a provider's paid orders and refunds into your invoices and payments, without I/O: one invoice per paid order,
/// checked against what it bills. Moving the subscription stays with <see cref="ProviderStateSync"/>.
/// </summary>
public static class ProviderPayments
{
    /// <summary>The line label for what a provider's discount took off.</summary>
    public const string DiscountLabel = "Provider discount";

    /// <summary>
    /// Whether <paramref name="order"/> settles <paramref name="invoice"/>: the same currency, and the amount paid, with
    /// the provider's discount, covers the total. A prorated order (a mid-period change) settles whatever it charged.
    /// </summary>
    /// <param name="order">The paid order.</param>
    /// <param name="invoice">The invoice it should settle.</param>
    /// <returns>Null when it settles, else the refusal.</returns>
    public static SubscriptionError? CheckOrder(ProviderOrder order, Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(invoice);
        if (!string.Equals(order.Currency, invoice.Currency, StringComparison.OrdinalIgnoreCase))
        {
            return SubscriptionError.Validation($"Order {order.OrderId} is in {order.Currency}; the invoice is in {invoice.Currency}.", nameof(order));
        }

        var total = CurrencyMinorUnits.ToMinor(invoice.Total, invoice.Currency);
        if (order.NetAmountMinor >= total)
        {
            return null;
        }

        if (order.DiscountAmountMinor > total)
        {
            return SubscriptionError.Validation($"Order {order.OrderId} reports a discount larger than the invoice total.", nameof(order));
        }

        return order.IsProrated || order.NetAmountMinor + order.DiscountAmountMinor >= total
            ? null
            : SubscriptionError.Validation($"Order {order.OrderId} paid less than the invoice total.", nameof(order));
    }

    /// <summary>
    /// The part of the provider's discount the invoice actually needed, in major units: up to the gap between the total
    /// and what was paid; zero when there was no discount or no gap.
    /// </summary>
    /// <param name="order">The paid order.</param>
    /// <param name="invoice">The invoice it settles.</param>
    /// <returns>The discount taken, in major units.</returns>
    public static decimal DiscountTaken(ProviderOrder order, Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(invoice);
        var total = CurrencyMinorUnits.ToMinor(invoice.Total, invoice.Currency);
        var taken = order.DiscountAmountMinor > 0 && total > order.NetAmountMinor
            ? Math.Min(order.DiscountAmountMinor, total - order.NetAmountMinor)
            : 0;
        return CurrencyMinorUnits.FromMinor(taken, invoice.Currency);
    }

    /// <summary>
    /// The invoice for a paid provider order, as the provider charged it: one line for the plan at the amount paid, with
    /// the provider's discount shown on it. Pay it with <see cref="RecordOrder"/>.
    /// </summary>
    /// <param name="order">The paid order.</param>
    /// <param name="subscription">The subscription it bills.</param>
    /// <param name="plan">The subscription's plan, for the line's name and the money-back window.</param>
    /// <returns>The open, unnumbered invoice, or the refusal.</returns>
    public static Result<Invoice> InvoiceOrder(ProviderOrder order, Subscription subscription, Plan plan) =>
        InvoiceOrder(order, subscription, plan, null);

    /// <summary>
    /// The invoice for a paid provider order, as the provider charged it: one line for the plan with the units the order
    /// reports, the unit amount before the provider's discount and the amount paid. With the subscription's
    /// <paramref name="price"/>, the line is named like a manual invoice's, and a discount that is the price's
    /// introductory discount at the provider (<see cref="Price.IntroProviderDiscountIds"/>) shows as an introductory
    /// period and is counted. Pay it with <see cref="RecordOrder"/>.
    /// </summary>
    /// <param name="order">The paid order.</param>
    /// <param name="subscription">The subscription it bills.</param>
    /// <param name="plan">The subscription's plan, for the line's name and the money-back window.</param>
    /// <param name="price">The subscription's price; null names the line after the plan and shows no introductory period.</param>
    /// <param name="texts">The words on the line; English by default.</param>
    /// <returns>The open, unnumbered invoice, or the refusal.</returns>
    public static Result<Invoice> InvoiceOrder(ProviderOrder order, Subscription subscription, Plan plan, Price? price, InvoiceTexts? texts = null)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(plan);
        if (order.SubscriberId is { } named && !string.Equals(named, subscription.SubscriberId, StringComparison.Ordinal))
        {
            return Result.Failure<Invoice>(SubscriptionError.Validation($"Order {order.OrderId} names another subscriber.", nameof(order)));
        }

        if (order.NetAmountMinor < 0 || order.DiscountAmountMinor < 0)
        {
            return Result.Failure<Invoice>(SubscriptionError.Validation($"Order {order.OrderId} reports a negative amount.", nameof(order)));
        }

        if (order.Quantity is < 1)
        {
            return Result.Failure<Invoice>(SubscriptionError.Validation($"Order {order.OrderId} reports fewer than one unit.", nameof(order)));
        }

        var words = texts ?? InvoiceTexts.English;
        var net = CurrencyMinorUnits.FromMinor(order.NetAmountMinor, order.Currency);
        var discount = CurrencyMinorUnits.FromMinor(order.DiscountAmountMinor, order.Currency);
        var units = order.Quantity ?? (price is { IsPerUnit: true } ? subscription.Quantity : null);
        var intro = price is not null
            && !order.IsProrated
            && discount > 0m
            && order.ProviderDiscountId is { } discountId
            && price.IntroProviderDiscountIds.Values.Contains(discountId, StringComparer.Ordinal)
            && subscription.IntroAppliesTo(price);
        var description = price is null ? plan.Name : words.Charge(plan, price, units);
        string? label = null;
        if (intro)
        {
            label = words.IntroductoryPrice;
        }
        else if (discount > 0m)
        {
            label = DiscountLabel;
        }

        var line = new InvoiceLine(InvoiceLineKind.Charge, description, units ?? 1, Math.Round((net + discount) / (units ?? 1), 4), net)
        {
            DiscountAmount = discount,
            DiscountLabel = label,
            IntroPeriod = intro ? subscription.IntroPeriodsUsed + 1 : null,
            IntroPeriods = intro ? subscription.IntroPeriods : null,
        };
        var invoice = Invoice.Issue(
            subscription.SubscriberId,
            subscription.Id,
            order.Currency,
            [line],
            order.PaidAt,
            order.PaidAt,
            order.PeriodStart,
            order.PeriodEnd,
            plan.MoneyBackDays);
        if (invoice.IsSuccess && intro)
        {
            subscription.UseIntroPeriod();
        }

        return invoice;
    }

    /// <summary>
    /// Records <paramref name="order"/> as the payment of <paramref name="invoice"/> and marks it paid. The subscription
    /// does not move here: the provider's state report moves it.
    /// </summary>
    /// <param name="order">The paid order: its id is the payment's reference.</param>
    /// <param name="invoice">The open invoice it settles.</param>
    /// <param name="provider">The provider's name (<see cref="PaymentProviders"/>).</param>
    /// <param name="method">How it was paid, as the provider reports it (card, wallet).</param>
    /// <returns>The payment to save, or the refusal (and nothing changed).</returns>
    public static Result<Payment> RecordOrder(ProviderOrder order, Invoice invoice, string provider, string method)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(invoice);
        if (invoice.Status != InvoiceStatus.Open)
        {
            return Result.Failure<Payment>(SubscriptionError.Conflict($"Invoice {invoice.Number ?? invoice.Id.ToString()} is {invoice.Status}, not open."));
        }

        if (CheckOrder(order, invoice) is { } refused)
        {
            return Result.Failure<Payment>(refused);
        }

        var net = CurrencyMinorUnits.FromMinor(order.NetAmountMinor, order.Currency);
        var payment = Payment.Record(invoice, provider, method, net, order.OrderId, order.PaidAt);
        if (!payment.IsSuccess)
        {
            return payment;
        }

        return invoice.MarkPaid(order.PaidAt) is { } notPaid ? Result.Failure<Payment>(notPaid) : payment;
    }

    /// <summary>
    /// Whether a refund the provider reports fits <paramref name="payment"/>: the same order, the same currency, and no
    /// more than was paid.
    /// </summary>
    /// <param name="refund">The refund reported.</param>
    /// <param name="payment">The payment recorded for the order.</param>
    /// <returns>Null when it fits, else the refusal.</returns>
    public static SubscriptionError? CheckRefund(ProviderRefundReport refund, Payment payment)
    {
        ArgumentNullException.ThrowIfNull(refund);
        ArgumentNullException.ThrowIfNull(payment);
        if (!string.Equals(Payment.Normalize(refund.OrderId), payment.NormalizedReference, StringComparison.Ordinal))
        {
            return SubscriptionError.Validation($"Refund {refund.RefundId} is for order {refund.OrderId}, not this payment.", nameof(refund));
        }

        if (!string.Equals(refund.Currency, payment.Currency, StringComparison.OrdinalIgnoreCase))
        {
            return SubscriptionError.Validation($"Refund {refund.RefundId} is in {refund.Currency}; the payment is in {payment.Currency}.", nameof(refund));
        }

        var amount = CurrencyMinorUnits.FromMinor(refund.AmountMinor, refund.Currency);
        return amount > 0m && amount <= payment.Amount
            ? null
            : SubscriptionError.Validation($"Refund {refund.RefundId} must be more than zero and no more than the payment.", nameof(refund));
    }
}
