using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.EntityFrameworkCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MasonLab.Subscriptions.EntityFrameworkCore.Persistence.Extensions;

/// <summary>Keeps verified webhook deliveries once each, so a redelivery is answered without being applied twice.</summary>
public static class PaymentWebhookInbox
{
    /// <summary>
    /// Stores a verified delivery in its own context and saves at once; null when the same provider event is already
    /// stored (a redelivery: answer it with success and do nothing).
    /// </summary>
    /// <remarks>Runs on a context of its own from <paramref name="contexts"/>, so it never saves your pending changes.</remarks>
    /// <typeparam name="TContext">Your context, with the subscription model applied.</typeparam>
    /// <param name="contexts">Your context factory (<c>AddDbContextFactory</c> or <c>AddPooledDbContextFactory</c>).</param>
    /// <param name="provider">The provider that sent it.</param>
    /// <param name="envelope">The verified event.</param>
    /// <param name="receivedAt">When it arrived (UTC).</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>The stored row, or null for a redelivery.</returns>
    public static async Task<PaymentWebhookEvent?> ReceiveAsync<TContext>(
        this IDbContextFactory<TContext> contexts,
        string provider,
        PaymentWebhookEnvelope envelope,
        DateTime receivedAt,
        CancellationToken cancellationToken = default)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(contexts);
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentNullException.ThrowIfNull(envelope);
        var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            if (await IsStoredAsync(context, provider, envelope.ProviderEventId, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            var row = new PaymentWebhookEvent
            {
                Provider = provider,
                ProviderEventId = envelope.ProviderEventId,
                EventType = envelope.EventType,
                Payload = envelope.Payload,
                ReceivedAt = receivedAt,
            };
            context.Add(row);
            try
            {
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return row;
            }
            catch (DbUpdateException)
            {
                context.Entry(row).State = EntityState.Detached;
                if (await IsStoredAsync(context, provider, envelope.ProviderEventId, cancellationToken).ConfigureAwait(false))
                {
                    // A concurrent delivery of the same event won the unique index.
                    return null;
                }

                throw;
            }
        }
    }

    /// <summary>The verified event a stored row holds, to map it again.</summary>
    /// <param name="row">A stored delivery.</param>
    /// <returns>Its envelope.</returns>
    public static PaymentWebhookEnvelope ToEnvelope(this PaymentWebhookEvent row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PaymentWebhookEnvelope(row.ProviderEventId, row.EventType, row.Payload);
    }

    private static async Task<bool> IsStoredAsync(DbContext context, string provider, string eventId, CancellationToken cancellationToken)
    {
        // A fresh query that ignores the failed insert still tracked.
        return await context.Set<PaymentWebhookEvent>().AsNoTracking()
            .AnyAsync(e => e.Provider == provider && e.ProviderEventId == eventId, cancellationToken)
            .ConfigureAwait(false);
    }
}
