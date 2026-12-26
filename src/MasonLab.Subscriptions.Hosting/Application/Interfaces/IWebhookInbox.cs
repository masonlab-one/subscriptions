using MasonLab.Subscriptions.Application.Providers.Models;
using MasonLab.Subscriptions.Hosting.Application.Models;
using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Hosting.Application.Interfaces;

/// <summary>
/// Where verified webhook deliveries are kept, once each, until processed. The default keeps them in the EF Core
/// inbox table; an app with its own table plugs in its own.
/// </summary>
public interface IWebhookInbox
{
    /// <summary>Stores a verified delivery once.</summary>
    /// <param name="provider">The provider that sent it.</param>
    /// <param name="envelope">The verified event.</param>
    /// <param name="receivedAt">When it arrived (UTC).</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>The new row's id, or null when the same provider event is already stored.</returns>
    Task<Guid?> StoreAsync(string provider, PaymentWebhookEnvelope envelope, DateTime receivedAt, CancellationToken cancellationToken = default);

    /// <summary>
    /// Claims a pending delivery for <paramref name="lease"/>, so no other worker processes it meanwhile; null when it is
    /// no longer pending or another worker holds it.
    /// </summary>
    /// <param name="id">The row's id.</param>
    /// <param name="now">Now (UTC).</param>
    /// <param name="lease">How long the claim holds.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>The claimed delivery, or null.</returns>
    Task<WebhookInboxEntry?> ClaimAsync(Guid id, DateTime now, TimeSpan lease, CancellationToken cancellationToken = default);

    /// <summary>Records how processing a claimed delivery ended, counts the attempt and releases the claim.</summary>
    /// <param name="id">The row's id.</param>
    /// <param name="completion">The outcome.</param>
    /// <param name="now">Now (UTC).</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>A task that completes when it is saved.</returns>
    Task CompleteAsync(Guid id, WebhookCompletion completion, DateTime now, CancellationToken cancellationToken = default);

    /// <summary>Makes an unmatched or failed delivery pending again, for a replay.</summary>
    /// <param name="id">The row's id.</param>
    /// <param name="now">Now (UTC).</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>True when it was reopened; false when it is not unmatched or failed.</returns>
    Task<bool> ReopenAsync(Guid id, DateTime now, CancellationToken cancellationToken = default);

    /// <summary>Pending deliveries due now and not claimed, oldest first.</summary>
    /// <param name="now">Now (UTC).</param>
    /// <param name="take">The most to return.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>Their ids.</returns>
    Task<IReadOnlyList<Guid>> ListDueAsync(DateTime now, int take, CancellationToken cancellationToken = default);

    /// <summary>Pending deliveries not claimed that arrived before <paramref name="receivedBefore"/>: lost on the way to a worker.</summary>
    /// <param name="receivedBefore">The cut-off (UTC).</param>
    /// <param name="now">Now (UTC).</param>
    /// <param name="take">The most to return.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>Their ids.</returns>
    Task<IReadOnlyList<Guid>> ListStaleAsync(DateTime receivedBefore, DateTime now, int take, CancellationToken cancellationToken = default);

    /// <summary>Deliveries with <paramref name="outcome"/>, newest first, for the staff list.</summary>
    /// <param name="outcome">Which ones, usually <see cref="WebhookOutcome.Unmatched"/> or <see cref="WebhookOutcome.Failed"/>.</param>
    /// <param name="skip">How many to skip.</param>
    /// <param name="take">The most to return.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The page.</returns>
    Task<IReadOnlyList<WebhookInboxEntry>> ListAsync(WebhookOutcome outcome, int skip, int take, CancellationToken cancellationToken = default);
}
