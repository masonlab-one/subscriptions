using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>Made-up subscribers, invoices, payments and webhooks, so every page of the dashboard has something to show.</summary>
internal static class SampleData
{
    public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["harbor-foods"] = "Harbor Foods",
        ["acme-labs"] = "Acme Labs",
        ["kestrel"] = "Kestrel Media",
        ["bluebird"] = "Bluebird Clinic",
        ["pine-st"] = "Pine Street Gym",
        ["delta-survey"] = "Delta Survey Co",
        ["marlow"] = "Marlow Prints",
        ["quill"] = "Quill Books",
        ["fjord"] = "Fjord Outdoor",
        ["tandem"] = "Tandem Cycles",
        ["juniper"] = "Juniper Cafe",
        ["gable"] = "Gable Homes",
        ["cobalt"] = "Cobalt Tutors",
        ["orchard"] = "Orchard Dental",
        ["summit"] = "Summit Freight",
        ["lantern"] = "Lantern Studio",
        ["copper"] = "Copper Kettle",
        ["meridian"] = "Meridian Law",
        ["willow"] = "Willow Nursery",
        ["atlas"] = "Atlas Robotics",
        ["harvest"] = "Harvest Market",
        ["nimbus"] = "Nimbus Analytics",
        ["redwood"] = "Redwood Builders",
        ["saffron"] = "Saffron Kitchen",
    };

    public static async Task SeedAsync(SampleBilling db, DateTime now, CancellationToken cancellationToken = default)
    {
        var team = new Plan("Team");
        var business = new Plan("Business");
        var enterprise = new Plan("Enterprise");
        db.AddRange(team, business, enterprise);
        var teamMonthly = Price.Create(team.Id, "USD", BillingInterval.Monthly, 49m).Value!;
        var teamYearly = Price.Create(team.Id, "USD", BillingInterval.Yearly, 490m).Value!;
        var businessMonthly = Price.Create(business.Id, "USD", BillingInterval.Monthly, 149m).Value!;
        var enterpriseMonthly = Price.Create(enterprise.Id, "USD", BillingInterval.Monthly, 1200m).Value!;
        db.AddRange(teamMonthly, teamYearly, businessMonthly, enterpriseMonthly);

        var day = now.Date;
        var number = 1100;
        var ids = Names.Keys.ToList();
        ids.Add("org_4821");
        var payments = new List<Payment>();
        for (var i = 0; i < ids.Count; i++)
        {
            var id = ids[i];
            var (price, provider) = (i % 7) switch
            {
                0 => (businessMonthly, PaymentProviders.Stripe),
                1 or 4 => (teamMonthly, PaymentProviders.Polar),
                2 => (businessMonthly, PaymentProviders.Polar),
                3 => (teamYearly, PaymentProviders.Stripe),
                5 => (enterpriseMonthly, PaymentProviders.Manual),
                _ => (teamMonthly, PaymentProviders.Stripe),
            };
            var subscription = new Subscription(id, price.PlanId, price.Id, provider);
            var end = day.AddDays(1 + (i * 3 % 26)).AddHours(9);
            var start = price.Interval == BillingInterval.Yearly ? end.AddYears(-1) : end.AddMonths(-1);
            if (i is 2 or 9 or 16)
            {
                subscription.StartTrial(start, end);
            }
            else
            {
                subscription.Activate(start, end);
            }

            if (provider != PaymentProviders.Manual)
            {
                subscription.BindProvider(provider, $"cus_{Hex(i, 6)}", $"sub_{Hex(i + 40, 8)}");
            }

            switch (id)
            {
                case "harbor-foods" or "summit":
                    subscription.MarkPastDue();
                    break;
                case "marlow":
                    subscription.MarkPastDue();
                    subscription.EnterGrace(day.AddDays(3));
                    break;
                case "fjord" or "redwood":
                    subscription.MarkPastDue();
                    subscription.EnterGrace(day.AddDays(-1));
                    subscription.Lock(LockReason.GraceEnded);
                    break;
                case "quill" or "willow":
                    subscription.Cancel(day.AddDays(-4), CancellationReason.TooExpensive);
                    break;
            }

            db.Add(subscription);

            // A trial has no invoices yet.
            if (subscription.State == SubscriptionState.Trialing)
            {
                continue;
            }

            // Three periods of invoices, each paid except the latest of a subscriber who owes money.
            for (var m = 3; m >= 1; m--)
            {
                var periodEnd = price.Interval == BillingInterval.Yearly ? end.AddYears(-(m - 1)) : end.AddMonths(-(m - 1));
                var periodStart = price.Interval == BillingInterval.Yearly ? periodEnd.AddYears(-1) : periodEnd.AddMonths(-1);
                var line = new InvoiceLine(InvoiceLineKind.Charge, $"{price.Interval} plan", 1, price.Amount, price.Amount);
                var invoice = Invoice.Issue(id, subscription.Id, price.Currency, [line], periodStart, periodStart.AddDays(14), periodStart, periodEnd).Value!;
                invoice.AssignNumber($"INV-{number++}");
                var owes = m == 1 && subscription.State is SubscriptionState.PastDue or SubscriptionState.Grace or SubscriptionState.Locked;
                if (owes && id == "fjord")
                {
                    invoice.Void();
                }
                else if (!owes && subscription.State != SubscriptionState.Trialing)
                {
                    var reference = provider switch
                    {
                        PaymentProviders.Stripe => $"ch_{Hex(number, 6)}",
                        PaymentProviders.Polar => $"ord_{Hex(number, 6)}",
                        _ => $"FT26-{88000 + number}",
                    };
                    var withheld = provider == PaymentProviders.Manual ? 60m : 0m;
                    var payment = Payment.Record(invoice, provider, provider == PaymentProviders.Manual ? "Bank transfer" : "Card",
                        price.Amount - withheld, reference, periodStart.AddHours(2), withheld).Value!;
                    invoice.MarkPaid(periodStart.AddHours(2));
                    if (id == "harbor-foods" && m == 2)
                    {
                        payment.MarkDisputed(day.AddDays(-1));
                    }

                    payments.Add(payment);
                }

                db.Add(invoice);
            }
        }

        db.AddRange(payments);
        db.AddRange(Webhooks(now));
        await db.SaveChangesAsync(cancellationToken);
    }

    private static IEnumerable<PaymentWebhookEvent> Webhooks(DateTime now)
    {
        var day = now.Date;
        var types = new[] { "subscription.updated", "order.paid", "invoice.paid", "charge.succeeded", "customer.updated" };
        for (var i = 0; i < 180; i++)
        {
            var at = now.AddDays(-(i % 7)).AddHours(-(1 + (i * 5 % 22))).AddMinutes(-(i * 7 % 60));
            var provider = i % 3 == 0 ? PaymentProviders.Stripe : PaymentProviders.Polar;
            yield return Webhook(provider, types[i % types.Length], $"evt_{Hex(i + 300, 6)}", at, WebhookOutcome.Applied, null, 1);
        }

        yield return Webhook(PaymentProviders.Stripe, "charge.succeeded", "evt_3Qx81k", now.AddMinutes(-50), WebhookOutcome.Failed, "Stripe answered 503", 4, now.AddMinutes(10));
        yield return Webhook(PaymentProviders.Stripe, "invoice.paid", "evt_3Qx7zd", now.AddHours(-2), WebhookOutcome.Failed, "Stripe answered 503", 5, now.AddMinutes(25));
        yield return Webhook(PaymentProviders.Polar, "order.paid", "ord_91c2e0", now.AddHours(-11), WebhookOutcome.Unmatched, "No subscriber has the customer id cus_71d0", 1);
        yield return Webhook(PaymentProviders.Polar, "order.paid", "ord_90fa37", day.AddDays(-1).AddHours(-2), WebhookOutcome.Unmatched, "No subscriber has the customer id cus_6e92", 1);
        yield return Webhook(PaymentProviders.Polar, "subscription.updated", "sub_4417bd", day.AddDays(-2), WebhookOutcome.Unmatched, "No plan is linked to this product", 1);
    }

    private static PaymentWebhookEvent Webhook(
        string provider, string type, string eventId, DateTime at, WebhookOutcome outcome, string? error, int attempts, DateTime? next = null) => new()
        {
            Provider = provider,
            ProviderEventId = eventId,
            EventType = type,
            Payload = System.Text.Json.JsonSerializer.Serialize(new
            {
                type,
                data = new { id = eventId, customer_id = "cus_71d0", amount = 14900, currency = "usd" },
            }),
            ReceivedAt = at,
            ProcessedAt = outcome == WebhookOutcome.Applied ? at.AddSeconds(2) : null,
            Attempts = attempts,
            Error = error,
            Outcome = outcome,
            NextAttemptAt = next,
        };

    private static string Hex(int seed, int length) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(BitConverter.GetBytes(seed)))[..length];
}
