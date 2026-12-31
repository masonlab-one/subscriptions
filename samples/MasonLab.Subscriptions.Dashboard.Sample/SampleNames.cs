using MasonLab.Subscriptions.Dashboard;

/// <summary>The names the sample app knows its subscribers by; one is left without a name.</summary>
internal sealed class SampleNames : ISubscriberNames
{
    public Task<IReadOnlyDictionary<string, string>> NamesAsync(IReadOnlyCollection<string> subscriberIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<string, string>>(
            subscriberIds.Where(SampleData.Names.ContainsKey).ToDictionary(id => id, id => SampleData.Names[id], StringComparer.Ordinal));

    public Task<IReadOnlyCollection<string>> SearchAsync(string text, int limit, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyCollection<string>>(
            [.. SampleData.Names.Where(n => n.Value.Contains(text, StringComparison.OrdinalIgnoreCase)).Select(n => n.Key).Take(limit)]);
}
