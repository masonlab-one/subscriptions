namespace MasonLab.Subscriptions.Hosting.Application.Models;

/// <summary>A provider that recently refused calls as unavailable, and until when it is left alone.</summary>
/// <param name="Provider">The provider's name.</param>
/// <param name="Until">No calls before this time (UTC).</param>
/// <param name="Reason">The last refusal's message.</param>
public sealed record ProviderHealthStatus(string Provider, DateTime Until, string Reason);
