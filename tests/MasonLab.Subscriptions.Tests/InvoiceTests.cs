using AwesomeAssertions;
using MasonLab.Subscriptions.Application.Invoices.Services;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Domain.Events;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Tests;

/// <summary>Invoices are issued open and unnumbered, numbered once, then paid or voided once.</summary>
public sealed class InvoiceTests
{
    private static readonly DateTime Now = new(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void The_total_is_rounded_to_the_currency_and_floors_at_zero()
    {
        Issue([new InvoiceLine(InvoiceLineKind.Charge, "Pro", 1, 10.005m, 10.005m)]).Total.Should().Be(10.01m);
        Issue([new InvoiceLine(InvoiceLineKind.Charge, "Pro", 1, 5m, 5m), new InvoiceLine(InvoiceLineKind.AccountCredit, "Credit", 1, -9m, -9m)])
            .Total.Should().Be(0m);
        Invoice.Issue("s", null, "jpy", [new InvoiceLine(InvoiceLineKind.Charge, "Pro", 1, 99.6m, 99.6m)], Now, Now, Now, Now).Value!
            .Total.Should().Be(100m, "the yen has no minor unit");
    }

    [Fact]
    public void Bad_input_is_refused()
    {
        InvoiceLine[] one = [new(InvoiceLineKind.Charge, "Pro", 1, 5m, 5m)];

        Invoice.Issue(" ", null, "USD", one, Now, Now, Now, Now).IsSuccess.Should().BeFalse();
        Invoice.Issue("s", null, "US", one, Now, Now, Now, Now).IsSuccess.Should().BeFalse();
        Invoice.Issue("s", null, "USD", [], Now, Now, Now, Now).IsSuccess.Should().BeFalse();
        Invoice.Issue("s", null, "USD", one, Now, Now.AddDays(-1), Now, Now).IsSuccess.Should().BeFalse();
        Invoice.Issue("s", null, "USD", one, Now, Now, Now, Now.AddDays(-1)).IsSuccess.Should().BeFalse();
    }

    [Fact]
    public void An_invoice_is_numbered_once_and_moves_out_of_open_once()
    {
        var invoice = Issue([new InvoiceLine(InvoiceLineKind.Charge, "Pro", 1, 5m, 5m)]);

        invoice.AssignNumber(InvoiceNumber.Format("INV-", 42)).Should().BeNull();
        invoice.Number.Should().Be("INV-000042");
        invoice.AssignNumber("INV-000043")!.Code.Should().Be(SubscriptionErrorCodes.Conflict);

        invoice.MarkPaid(Now).Should().BeNull();
        invoice.PaidAt.Should().Be(Now);
        invoice.Void()!.Code.Should().Be(SubscriptionErrorCodes.Conflict);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("INV-", true)]
    [InlineData("acme.2027_", true)]
    [InlineData("INV ", false)]
    [InlineData("فاتورة", false)]
    [InlineData("ABCDEFGHIJKLMNOPQ", false)]
    public void Prefixes_are_short_ascii(string prefix, bool valid) => InvoiceNumber.IsValidPrefix(prefix).Should().Be(valid);

    [Fact]
    public void Payments_record_positive_amounts_and_track_disputes()
    {
        var invoice = Issue([new InvoiceLine(InvoiceLineKind.Charge, "Pro", 1, 5m, 5m)]);

        Payment.Record(invoice, "Manual", "cash", 0m, "r", Now).IsSuccess.Should().BeFalse();
        Payment.Record(invoice, "Manual", "cash", 5m, " ", Now).IsSuccess.Should().BeFalse();
        Payment.Record(invoice, "not valid!", "cash", 5m, "r", Now).IsSuccess.Should().BeFalse();

        var payment = Payment.Record(invoice, "Manual", "cash", 5m, "r-9", Now).Value!;
        payment.Currency.Should().Be("USD");
        payment.SubscriberId.Should().Be("subscriber-1");
        payment.MarkDisputed(Now).Should().BeNull();
        payment.MarkDisputed(Now)!.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        payment.ClearDispute().Should().BeNull();
        payment.Status.Should().Be(PaymentStatus.Received);
    }

    [Fact]
    public void A_lost_dispute_is_final_and_keeps_when_it_was_opened()
    {
        var invoice = Issue([new InvoiceLine(InvoiceLineKind.Charge, "Pro", 1, 5m, 5m)]);
        var payment = Payment.Record(invoice, "Manual", "cash", 5m, "r-9", Now).Value!;
        payment.MarkDisputed(Now).Should().BeNull();

        payment.MarkDisputeLost(Now.AddDays(30)).Should().BeNull();

        (payment.Status, payment.DisputedAt).Should().Be((PaymentStatus.DisputeLost, Now));
        payment.MarkDisputeLost(Now.AddDays(31))!.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        payment.ClearDispute()!.Code.Should().Be(SubscriptionErrorCodes.Conflict);
        payment.DomainEvents.Last().Should().Be(new PaymentDisputeLost(payment.Id, invoice.Id, "subscriber-1", Now.AddDays(30)));
    }

    private static Invoice Issue(InvoiceLine[] lines) =>
        Invoice.Issue("subscriber-1", Guid.NewGuid(), "usd", lines, Now, Now.AddDays(7), Now, Now.AddMonths(1)).Value!;
}
