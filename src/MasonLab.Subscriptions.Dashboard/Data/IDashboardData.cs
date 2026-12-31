using MasonLab.Subscriptions.Dashboard.Data.Models;

namespace MasonLab.Subscriptions.Dashboard.Data;

/// <summary>What the dashboard's pages read. Every method only reads.</summary>
internal interface IDashboardData
{
    Task<Overview> OverviewAsync(CancellationToken cancellationToken);

    /// <summary>The tab counts of one list, for its provider and search filters (the tab and page are ignored).</summary>
    Task<IReadOnlyDictionary<string, int>> CountsAsync(DashboardList list, ListQuery query, CancellationToken cancellationToken);

    Task<ListPage<SubscriberRow>> SubscribersAsync(ListQuery query, CancellationToken cancellationToken);

    Task<SubscriberDetail?> SubscriberAsync(Guid id, CancellationToken cancellationToken);

    Task<ListPage<InvoiceRow>> InvoicesAsync(ListQuery query, CancellationToken cancellationToken);

    Task<ListPage<PaymentRow>> PaymentsAsync(ListQuery query, CancellationToken cancellationToken);

    Task<IReadOnlyList<ProviderView>> ProvidersAsync(CancellationToken cancellationToken);

    Task<WebhookPage> WebhooksAsync(ListQuery query, CancellationToken cancellationToken);

    Task<WebhookDetail?> WebhookAsync(Guid id, CancellationToken cancellationToken);
}
