using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;
using MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;
using MasonLab.Subscriptions.Hosting.Application.Interfaces;
using MasonLab.Subscriptions.Hosting.Application.Models;
using MasonLab.Subscriptions.SharedKernel.Enums;
using Microsoft.EntityFrameworkCore;

namespace MasonLab.Subscriptions.Hosting.Persistence.Stores;

/// <summary>The default inbox: the EF Core webhook table, claimed with a lease column so several servers can share it.</summary>
/// <typeparam name="TContext">Your context, with the subscription model applied.</typeparam>
/// <param name="contexts">Your context factory.</param>
public sealed class EfWebhookInbox<TContext>(IDbContextFactory<TContext> contexts) : IWebhookInbox
    where TContext : DbContext
{
    /// <summary>The longest error kept on a row.</summary>
    public const int MaxErrorLength = 2048;

    /// <inheritdoc />
    public async Task<Guid?> StoreAsync(string provider, PaymentWebhookEnvelope envelope, DateTime receivedAt, CancellationToken cancellationToken = default)
    {
        var row = await contexts.ReceiveAsync(provider, envelope, receivedAt, cancellationToken).ConfigureAwait(false);
        return row?.Id;
    }

    /// <inheritdoc />
    public async Task<WebhookInboxEntry?> ClaimAsync(Guid id, DateTime now, TimeSpan lease, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lease, TimeSpan.Zero);
        var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            // One statement that rechecks the condition, so two workers never both win the row.
            var claimedUntil = now + lease;
            var claimed = await Claimable(context, now)
                .Where(e => e.Id == id)
                .ExecuteUpdateAsync(set => set.SetProperty(e => e.ClaimedUntil, claimedUntil), cancellationToken)
                .ConfigureAwait(false);
            if (claimed == 0)
            {
                return null;
            }

            var row = await context.Set<PaymentWebhookEvent>().AsNoTracking().SingleAsync(e => e.Id == id, cancellationToken).ConfigureAwait(false);
            return ToEntry(row);
        }
    }

    /// <inheritdoc />
    public async Task CompleteAsync(Guid id, WebhookCompletion completion, DateTime now, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(completion);
        var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var row = await context.Set<PaymentWebhookEvent>().SingleAsync(e => e.Id == id, cancellationToken).ConfigureAwait(false);
            row.Attempts++;
            row.Outcome = completion.Outcome;
            row.Error = Trim(completion.Error);
            row.ClaimedUntil = null;
            row.NextAttemptAt = completion.Outcome == WebhookOutcome.Pending ? completion.NextAttemptAt : null;
            row.ProcessedAt = completion.Outcome == WebhookOutcome.Pending ? null : now;
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<bool> ReopenAsync(Guid id, DateTime now, CancellationToken cancellationToken = default)
    {
        var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var reopened = await context.Set<PaymentWebhookEvent>()
                .Where(e => e.Id == id && (e.Outcome == WebhookOutcome.Unmatched || e.Outcome == WebhookOutcome.Failed))
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(e => e.Outcome, WebhookOutcome.Pending)
                        .SetProperty(e => e.ProcessedAt, (DateTime?)null)
                        .SetProperty(e => e.NextAttemptAt, now)
                        .SetProperty(e => e.Attempts, 0)
                        .SetProperty(e => e.ClaimedUntil, (DateTime?)null),
                    cancellationToken)
                .ConfigureAwait(false);
            return reopened > 0;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> ListDueAsync(DateTime now, int take, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            return await Claimable(context, now)
                .Where(e => e.NextAttemptAt == null || e.NextAttemptAt <= now)
                .OrderBy(e => e.ReceivedAt)
                .Select(e => e.Id)
                .Take(take)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> ListStaleAsync(DateTime receivedBefore, DateTime now, int take, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            return await Claimable(context, now)
                .Where(e => e.ReceivedAt < receivedBefore && (e.NextAttemptAt == null || e.NextAttemptAt <= now))
                .OrderBy(e => e.ReceivedAt)
                .Select(e => e.Id)
                .Take(take)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<WebhookInboxEntry>> ListAsync(WebhookOutcome outcome, int skip, int take, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var rows = await context.Set<PaymentWebhookEvent>().AsNoTracking()
                .Where(e => e.Outcome == outcome)
                .OrderByDescending(e => e.ReceivedAt)
                .ThenBy(e => e.Id)
                .Skip(skip)
                .Take(take)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return [.. rows.Select(ToEntry)];
        }
    }

    private static IQueryable<PaymentWebhookEvent> Claimable(DbContext context, DateTime now) =>
        context.Set<PaymentWebhookEvent>()
            .Where(e => e.Outcome == WebhookOutcome.Pending && e.ProcessedAt == null && (e.ClaimedUntil == null || e.ClaimedUntil <= now));

    private static WebhookInboxEntry ToEntry(PaymentWebhookEvent row) =>
        new(row.Id, row.Provider, row.ToEnvelope(), row.ReceivedAt, row.Attempts, row.Outcome)
        {
            Error = row.Error,
            ProcessedAt = row.ProcessedAt,
            NextAttemptAt = row.NextAttemptAt,
        };

    private static string? Trim(string? error) => error is { Length: > MaxErrorLength } ? error[..MaxErrorLength] : error;
}
