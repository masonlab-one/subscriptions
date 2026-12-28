using System.Text.Json;
using System.Text.Json.Serialization;

namespace MasonLab.Subscriptions.Dashboard;

/// <summary>JSON for the page list, without reflection.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(DashboardPageEntry[]))]
internal sealed partial class DashboardJsonContext : JsonSerializerContext;
