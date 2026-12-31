using System.Text.Json;
using System.Text.Json.Serialization;
using MasonLab.Subscriptions.Dashboard.Data.Models;

namespace MasonLab.Subscriptions.Dashboard;

/// <summary>JSON for the dashboard's endpoints, without reflection.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, Converters = [typeof(UtcDateTimeConverter)])]
[JsonSerializable(typeof(DashboardPageEntry[]))]
[JsonSerializable(typeof(Overview))]
[JsonSerializable(typeof(ListPage<SubscriberRow>))]
[JsonSerializable(typeof(SubscriberDetail))]
[JsonSerializable(typeof(ListPage<InvoiceRow>))]
[JsonSerializable(typeof(ListPage<PaymentRow>))]
[JsonSerializable(typeof(IReadOnlyList<ProviderView>))]
[JsonSerializable(typeof(WebhookPage))]
[JsonSerializable(typeof(WebhookDetail))]
[JsonSerializable(typeof(Data.CachedCounts))]
internal sealed partial class DashboardJsonContext : JsonSerializerContext;
