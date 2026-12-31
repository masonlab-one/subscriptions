using MasonLab.Subscriptions.Application.Interfaces;
using MasonLab.Subscriptions.Dashboard.Data.Models;
using MasonLab.Subscriptions.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;
using MasonLab.Subscriptions.Hosting.Application.Services;
using MasonLab.Subscriptions.Infrastructure.Payments;
using MasonLab.Subscriptions.SharedKernel.Enums;
using Microsoft.EntityFrameworkCore;

namespace MasonLab.Subscriptions.Dashboard.Data;

/// <summary>
/// Reads the dashboard's figures from the app's EF Core tables, across every subscriber (the subscriber filter is
/// ignored), without tracking. Names come from the app's <see cref="ISubscriberNames"/> when it registers one.
/// </summary>
internal sealed class EfDashboardData<TContext>(
    IDbContextFactory<TContext> contexts,
    TimeProvider time,
    IServiceProvider services) : IDashboardData
    where TContext : DbContext
{
    private ISubscriberNames? Names => services.GetService(typeof(ISubscriberNames)) as ISubscriberNames;

    private PaymentProviderRegistry? Registry => services.GetService(typeof(PaymentProviderRegistry)) as PaymentProviderRegistry;

    private ProviderHealth? Health => services.GetService(typeof(ProviderHealth)) as ProviderHealth;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Overview> OverviewAsync(CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var now = Now;
        var today = DateOnly.FromDateTime(now);

        var states = await CountAsync(Subscriptions(context), s => s.State, cancellationToken).ConfigureAwait(false);
        var trialsEnding = await Subscriptions(context)
            .CountAsync(s => s.State == SubscriptionState.Trialing && s.PeriodEnd <= now.AddDays(7), cancellationToken).ConfigureAwait(false);

        var renewalEnd = now.Date.AddDays(14);
        var renewals = await Subscriptions(context)
            .Where(s => DashboardQueryDefaults.Serving.Contains(s.State) && !s.CancelAtPeriodEnd && s.RenewalAt >= now.Date && s.RenewalAt < renewalEnd)
            .Select(s => s.RenewalAt)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var webhooksSince = now.Date.AddDays(-6);
        var received = await context.Set<PaymentWebhookEvent>().AsNoTracking()
            .Where(e => e.ReceivedAt >= webhooksSince)
            .Select(e => e.ReceivedAt)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var outcomes = await CountAsync(context.Set<PaymentWebhookEvent>().AsNoTracking(), e => e.Outcome, cancellationToken).ConfigureAwait(false);

        var disputed = await Payments(context)
            .Where(p => p.Status == PaymentStatus.Disputed)
            .OrderByDescending(p => p.DisputedAt)
            .Take(5)
            .Select(p => new { p.Id, p.SubscriberId, p.Provider, p.Amount, p.Currency })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var names = await NamesAsync(disputed.Select(p => p.SubscriberId), cancellationToken).ConfigureAwait(false);

        var providers = await ProvidersAsync(context, cancellationToken).ConfigureAwait(false);

        return new Overview(
            now,
            states,
            trialsEnding,
            Days(renewals, today, 14),
            Days(received, today.AddDays(-6), 7),
            outcomes.GetValueOrDefault(nameof(WebhookOutcome.Failed)),
            outcomes.GetValueOrDefault(nameof(WebhookOutcome.Unmatched)),
            [.. disputed.Select(p => new DisputedPayment(p.Id, p.SubscriberId, names.GetValueOrDefault(p.SubscriberId), p.Provider, p.Amount, p.Currency))],
            [.. providers.Where(p => p.PausedUntil is not null)]);
    }

    public async Task<IReadOnlyDictionary<string, int>> CountsAsync(DashboardList list, ListQuery query, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return list switch
        {
            DashboardList.Subscribers => await CountAsync(
                await SubscribersOfAsync(context, query, cancellationToken).ConfigureAwait(false), s => s.State, cancellationToken).ConfigureAwait(false),
            DashboardList.Invoices => await InvoiceCountsAsync(
                await InvoicesOfAsync(context, query, cancellationToken).ConfigureAwait(false), Now, cancellationToken).ConfigureAwait(false),
            DashboardList.Payments => await CountAsync(
                await PaymentsOfAsync(context, query, cancellationToken).ConfigureAwait(false), p => p.Status, cancellationToken).ConfigureAwait(false),
            _ => await CountAsync(WebhooksOf(context, query), e => e.Outcome, cancellationToken).ConfigureAwait(false),
        };
    }

    public async Task<ListPage<SubscriberRow>> SubscribersAsync(ListQuery query, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var filtered = await SubscribersOfAsync(context, query, cancellationToken).ConfigureAwait(false);
        var counts = query.Counts ?? await CountAsync(filtered, s => s.State, cancellationToken).ConfigureAwait(false);
        if (Enum.TryParse<SubscriptionState>(query.Tab, out var state))
        {
            filtered = filtered.Where(s => s.State == state);
        }

        var total = await filtered.CountAsync(cancellationToken).ConfigureAwait(false);
        var page = await filtered
            .OrderBy(s => s.State == SubscriptionState.PastDue ? 0 : s.State == SubscriptionState.Grace ? 1 : 2)
            .ThenBy(s => s.PeriodEnd)
            .ThenBy(s => s.Id)
            .Skip(query.Skip).Take(ListQuery.PageSize)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var rows = await RowsAsync(context, page, cancellationToken).ConfigureAwait(false);
        return new ListPage<SubscriberRow>(total, counts, rows, query.CountsAsOf);
    }

    public async Task<SubscriberDetail?> SubscriberAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var subscription = await Subscriptions(context).FirstOrDefaultAsync(s => s.Id == id, cancellationToken).ConfigureAwait(false);
        if (subscription is null)
        {
            return null;
        }

        var row = (await RowsAsync(context, [subscription], cancellationToken).ConfigureAwait(false))[0];
        var invoices = await Invoices(context)
            .Where(i => i.SubscriptionId == id)
            .OrderByDescending(i => i.IssuedAt)
            .Take(24)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var invoiceIds = invoices.Select(i => i.Id).ToList();
        var payments = await Payments(context)
            .Where(p => invoiceIds.Contains(p.InvoiceId))
            .OrderByDescending(p => p.ReceivedAt)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (row.Name is { } name)
        {
            names[row.SubscriberId] = name;
        }

        var numbers = invoices.ToDictionary(i => i.Id, i => i.Number);
        return new SubscriberDetail(
            row,
            subscription.Quantity,
            subscription.PeriodStart,
            subscription.AccessState.ToString(),
            subscription.CancelAtPeriodEnd,
            subscription.ContractTermEnd,
            subscription.ProviderCustomerId,
            subscription.ProviderSubscriptionId,
            subscription.ProviderModifiedAt,
            [.. invoices.Select(i => InvoiceRowOf(i, row.Provider, names))],
            [.. payments.Select(p => PaymentRowOf(p, numbers.GetValueOrDefault(p.InvoiceId), names))]);
    }

    public async Task<ListPage<InvoiceRow>> InvoicesAsync(ListQuery query, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var now = Now;
        var invoices = await InvoicesOfAsync(context, query, cancellationToken).ConfigureAwait(false);
        var counts = query.Counts ?? await InvoiceCountsAsync(invoices, now, cancellationToken).ConfigureAwait(false);

        invoices = query.Tab switch
        {
            "Overdue" => invoices.Where(i => i.Status == InvoiceStatus.Open && i.DueAt < now),
            _ when Enum.TryParse<InvoiceStatus>(query.Tab, out var status) => invoices.Where(i => i.Status == status),
            _ => invoices,
        };

        var total = await invoices.CountAsync(cancellationToken).ConfigureAwait(false);
        var page = await invoices.OrderByDescending(i => i.IssuedAt).ThenBy(i => i.Id)
            .Skip(query.Skip).Take(ListQuery.PageSize)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var providers = await ProvidersOfAsync(context, page.Select(i => i.SubscriptionId), cancellationToken).ConfigureAwait(false);
        var names = await NamesAsync(page.Select(i => i.SubscriberId), cancellationToken).ConfigureAwait(false);
        return new ListPage<InvoiceRow>(total, counts,
            [.. page.Select(i => InvoiceRowOf(i, i.SubscriptionId is { } s ? providers.GetValueOrDefault(s) : null, names))], query.CountsAsOf);
    }

    public async Task<ListPage<PaymentRow>> PaymentsAsync(ListQuery query, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var payments = await PaymentsOfAsync(context, query, cancellationToken).ConfigureAwait(false);
        var counts = query.Counts ?? await CountAsync(payments, p => p.Status, cancellationToken).ConfigureAwait(false);
        if (Enum.TryParse<PaymentStatus>(query.Tab, out var status))
        {
            payments = payments.Where(p => p.Status == status);
        }

        var total = await payments.CountAsync(cancellationToken).ConfigureAwait(false);
        var page = await payments.OrderByDescending(p => p.ReceivedAt).ThenBy(p => p.Id)
            .Skip(query.Skip).Take(ListQuery.PageSize)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var invoiceIds = page.Select(p => p.InvoiceId).Distinct().ToList();
        var numbers = await Invoices(context).Where(i => invoiceIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Number })
            .ToDictionaryAsync(i => i.Id, i => i.Number, cancellationToken).ConfigureAwait(false);
        var names = await NamesAsync(page.Select(p => p.SubscriberId), cancellationToken).ConfigureAwait(false);
        return new ListPage<PaymentRow>(total, counts, [.. page.Select(p => PaymentRowOf(p, numbers.GetValueOrDefault(p.InvoiceId), names))], query.CountsAsOf);
    }

    public async Task<IReadOnlyList<ProviderView>> ProvidersAsync(CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await ProvidersAsync(context, cancellationToken).ConfigureAwait(false);
    }

    public async Task<WebhookPage> WebhooksAsync(ListQuery query, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var events = WebhooksOf(context, query);
        var counts = query.Counts ?? await CountAsync(events, e => e.Outcome, cancellationToken).ConfigureAwait(false);
        events = query.Tab switch
        {
            null or "" or "ToCheck" => events.Where(e => e.Outcome == WebhookOutcome.Failed || e.Outcome == WebhookOutcome.Unmatched),
            "All" => events,
            _ when Enum.TryParse<WebhookOutcome>(query.Tab, out var outcome) => events.Where(e => e.Outcome == outcome),
            _ => events,
        };

        var total = await events.CountAsync(cancellationToken).ConfigureAwait(false);
        var page = await events.OrderByDescending(e => e.ReceivedAt).ThenBy(e => e.Id)
            .Skip(query.Skip).Take(ListQuery.PageSize)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var today = DateOnly.FromDateTime(Now);
        var since = Now.Date.AddDays(-6);
        var received = await context.Set<PaymentWebhookEvent>().AsNoTracking()
            .Where(e => e.ReceivedAt >= since)
            .Select(e => e.ReceivedAt)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return new WebhookPage(
            new ListPage<WebhookRow>(total, counts, [.. page.Select(WebhookRowOf)], query.CountsAsOf),
            Days(received, today.AddDays(-6), 7));
    }

    public async Task<WebhookDetail?> WebhookAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var row = await context.Set<PaymentWebhookEvent>().AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, cancellationToken).ConfigureAwait(false);
        return row is null ? null : new WebhookDetail(WebhookRowOf(row), row.Payload, row.ProcessedAt);
    }

    private static IQueryable<Subscription> Subscriptions(TContext context) =>
        context.Set<Subscription>().AsNoTracking().IgnoreQueryFilters(DashboardQueryDefaults.SubscriberFilter);

    private static IQueryable<Invoice> Invoices(TContext context) =>
        context.Set<Invoice>().AsNoTracking().IgnoreQueryFilters(DashboardQueryDefaults.SubscriberFilter);

    private static IQueryable<Payment> Payments(TContext context) =>
        context.Set<Payment>().AsNoTracking().IgnoreQueryFilters(DashboardQueryDefaults.SubscriberFilter);

    private async Task<IQueryable<Subscription>> SubscribersOfAsync(TContext context, ListQuery query, CancellationToken cancellationToken)
    {
        var filtered = Subscriptions(context);
        if (query.Provider is { } provider)
        {
            filtered = filtered.Where(s => s.Provider == provider);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var text = query.Search.Trim();
            var named = await NamedAsync(text, cancellationToken).ConfigureAwait(false);
            filtered = filtered.Where(s => s.SubscriberId.Contains(text) || named.Contains(s.SubscriberId));
        }

        return filtered;
    }

    private async Task<IQueryable<Invoice>> InvoicesOfAsync(TContext context, ListQuery query, CancellationToken cancellationToken)
    {
        var invoices = Invoices(context);
        if (query.Provider is { } provider)
        {
            var ids = Subscriptions(context).Where(s => s.Provider == provider).Select(s => (Guid?)s.Id);
            invoices = invoices.Where(i => ids.Contains(i.SubscriptionId));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var text = query.Search.Trim();
            var named = await NamedAsync(text, cancellationToken).ConfigureAwait(false);
            invoices = invoices.Where(i => i.SubscriberId.Contains(text) || (i.Number != null && i.Number.Contains(text)) || named.Contains(i.SubscriberId));
        }

        return invoices;
    }

    private async Task<IQueryable<Payment>> PaymentsOfAsync(TContext context, ListQuery query, CancellationToken cancellationToken)
    {
        var payments = Payments(context);
        if (query.Provider is { } provider)
        {
            payments = payments.Where(p => p.Provider == provider);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var text = query.Search.Trim();
            var named = await NamedAsync(text, cancellationToken).ConfigureAwait(false);
            payments = payments.Where(p => p.SubscriberId.Contains(text) || p.Reference.Contains(text) || named.Contains(p.SubscriberId));
        }

        return payments;
    }

    private static IQueryable<PaymentWebhookEvent> WebhooksOf(TContext context, ListQuery query)
    {
        var events = context.Set<PaymentWebhookEvent>().AsNoTracking();
        if (query.Provider is { } provider)
        {
            events = events.Where(e => e.Provider == provider);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var text = query.Search.Trim();
            events = events.Where(e => e.ProviderEventId.Contains(text) || e.EventType.Contains(text));
        }

        return events;
    }

    private static async Task<IReadOnlyDictionary<string, int>> InvoiceCountsAsync(IQueryable<Invoice> invoices, DateTime now, CancellationToken cancellationToken)
    {
        var byStatus = await CountAsync(invoices, i => i.Status, cancellationToken).ConfigureAwait(false);
        var overdue = await invoices.CountAsync(i => i.Status == InvoiceStatus.Open && i.DueAt < now, cancellationToken).ConfigureAwait(false);
        return new Dictionary<string, int>(byStatus, StringComparer.Ordinal) { ["Overdue"] = overdue };
    }

    private static async Task<IReadOnlyDictionary<string, int>> CountAsync<T, TKey>(
        IQueryable<T> rows, System.Linq.Expressions.Expression<Func<T, TKey>> key, CancellationToken cancellationToken)
        where TKey : struct, Enum
    {
        var counts = await rows.GroupBy(key).Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return counts.ToDictionary(c => c.Key.ToString(), c => c.Count, StringComparer.Ordinal);
    }

    private static List<DayCount> Days(IEnumerable<DateTime> times, DateOnly first, int days)
    {
        var byDay = times.GroupBy(DateOnly.FromDateTime).ToDictionary(g => g.Key, g => g.Count());
        return [.. Enumerable.Range(0, days).Select(i => first.AddDays(i)).Select(d => new DayCount(d, byDay.GetValueOrDefault(d)))];
    }

    private async Task<IReadOnlyDictionary<string, string>> NamesAsync(IEnumerable<string> subscriberIds, CancellationToken cancellationToken)
    {
        var ids = subscriberIds.Distinct(StringComparer.Ordinal).ToList();
        if (Names is not { } names || ids.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        return await names.NamesAsync(ids, cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<SubscriberRow>> RowsAsync(TContext context, IReadOnlyCollection<Subscription> page, CancellationToken cancellationToken)
    {
        var priceIds = page.Select(s => s.PriceId).OfType<Guid>().Distinct().ToList();
        var planIds = page.Select(s => s.PlanId).Distinct().ToList();
        var prices = await context.Set<Price>().AsNoTracking().Where(p => priceIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken).ConfigureAwait(false);
        var plans = await context.Set<Plan>().AsNoTracking().Where(p => planIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken).ConfigureAwait(false);
        var names = await NamesAsync(page.Select(s => s.SubscriberId), cancellationToken).ConfigureAwait(false);

        return [.. page.Select(s =>
        {
            var price = s.PriceId is { } id ? prices.GetValueOrDefault(id) : null;
            var (next, nextAt) = Next(s);
            return new SubscriberRow(
                s.Id,
                s.SubscriberId,
                names.GetValueOrDefault(s.SubscriberId),
                s.State.ToString(),
                plans.GetValueOrDefault(s.PlanId) ?? string.Empty,
                price?.Interval.ToString(),
                string.IsNullOrEmpty(s.Provider) ? null : s.Provider,
                s.PeriodEnd,
                next,
                nextAt,
                price?.AmountFor(s.Quantity),
                price?.Currency);
        })];
    }

    /// <summary>The subscriber ids whose names hold the text, when the app tells the dashboard its names.</summary>
    private async Task<IReadOnlyCollection<string>> NamedAsync(string text, CancellationToken cancellationToken) =>
        Names is { } names ? await names.SearchAsync(text, 200, cancellationToken).ConfigureAwait(false) : [];

    /// <summary>What happens when the current period ends, as the list's "Then" column says it.</summary>
    private static (string Next, DateTime? At) Next(Subscription s) => s.State switch
    {
        SubscriptionState.PastDue => ("PaymentRetrying", null),
        SubscriptionState.Grace => ("LocksAt", s.GraceEndsAt),
        SubscriptionState.Locked or SubscriptionState.Incomplete => ("NoAccess", null),
        SubscriptionState.Trialing when string.IsNullOrEmpty(s.Provider) || s.CancelAtPeriodEnd => ("EndsNotBilled", s.PeriodEnd),
        SubscriptionState.Trialing => ("FirstPayment", s.PeriodEnd),
        _ when s.CancelAtPeriodEnd => ("EndsCanceled", s.PeriodEnd),
        _ when s.ContractTermEnd is { } end && end <= s.PeriodEnd => ("ContractEnds", end),
        _ => ("Renews", s.RenewalAt),
    };

    private static async Task<Dictionary<Guid, string>> ProvidersOfAsync(TContext context, IEnumerable<Guid?> subscriptionIds, CancellationToken cancellationToken)
    {
        var ids = subscriptionIds.OfType<Guid>().Distinct().ToList();
        return await Subscriptions(context).Where(s => ids.Contains(s.Id))
            .Select(s => new { s.Id, s.Provider })
            .ToDictionaryAsync(s => s.Id, s => s.Provider, cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<ProviderView>> ProvidersAsync(TContext context, CancellationToken cancellationToken)
    {
        var now = Now;
        var registry = Registry;
        var names = (registry?.Names ?? []).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var active = await Subscriptions(context).Where(s => DashboardQueryDefaults.Serving.Contains(s.State))
            .GroupBy(s => s.Provider).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken).ConfigureAwait(false);
        var events = context.Set<PaymentWebhookEvent>().AsNoTracking();
        var lastWebhook = await events.GroupBy(e => e.Provider).Select(g => new { g.Key, Last = g.Max(e => e.ReceivedAt) })
            .ToDictionaryAsync(g => g.Key, g => g.Last, cancellationToken).ConfigureAwait(false);
        var toCheck = await events.Where(e => e.Outcome == WebhookOutcome.Failed || e.Outcome == WebhookOutcome.Unmatched)
            .GroupBy(e => e.Provider).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken).ConfigureAwait(false);
        var paused = (Health?.Unavailable(now) ?? []).ToDictionary(h => h.Provider, StringComparer.Ordinal);

        return [.. names.Select(name => new ProviderView(
            name,
            paused.GetValueOrDefault(name)?.Until,
            paused.GetValueOrDefault(name)?.Reason,
            active.GetValueOrDefault(name),
            lastWebhook.TryGetValue(name, out var last) ? last : null,
            toCheck.GetValueOrDefault(name),
            Roles(registry!, name)))];
    }

    private static List<string> Roles(PaymentProviderRegistry registry, string name)
    {
        var roles = new List<string>();
        if (registry.TryResolve<IPaymentCheckout>(name) is not null)
        {
            roles.Add("Checkout");
        }

        if (registry.TryResolve<IPaymentSubscriptionControl>(name) is not null)
        {
            roles.Add("CancelAndResume");
            roles.Add("Portal");
        }

        if (registry.TryResolve<IPaymentPlanChange>(name) is not null)
        {
            roles.Add("ChangePlan");
        }

        if (registry.TryResolve<IPaymentRefunds>(name) is not null)
        {
            roles.Add("Refund");
        }

        return roles;
    }

    private InvoiceRow InvoiceRowOf(Invoice i, string? provider, IReadOnlyDictionary<string, string> names) =>
        new(i.Id, i.SubscriberId, names.GetValueOrDefault(i.SubscriberId), i.SubscriptionId, i.Number,
            i.Status == InvoiceStatus.Open && i.DueAt < Now ? "Overdue" : i.Status.ToString(),
            provider, i.IssuedAt, i.DueAt, i.Total, i.Currency);

    private static PaymentRow PaymentRowOf(Payment p, string? invoiceNumber, IReadOnlyDictionary<string, string> names) =>
        new(p.Id, p.SubscriberId, names.GetValueOrDefault(p.SubscriberId), invoiceNumber, p.Status.ToString(), p.Provider,
            p.Reference, p.ReceivedAt, p.WithheldAmount, p.Amount, p.Currency);

    private static WebhookRow WebhookRowOf(PaymentWebhookEvent e) =>
        new(e.Id, e.Provider, e.EventType, e.ProviderEventId, e.Outcome.ToString(), e.Error, e.Attempts, e.NextAttemptAt, e.ReceivedAt);
}
