namespace MasonLab.Subscriptions.Dashboard;

/// <summary>
/// Optional: gives subscriber ids the names your app knows them by, so the dashboard shows "Harbor Foods" rather than
/// <c>org_4821</c>. Register your implementation in the services; without one the dashboard shows the ids.
/// </summary>
public interface ISubscriberNames
{
    /// <summary>The names of the given subscribers. Leave out an id you have no name for.</summary>
    /// <param name="subscriberIds">Up to one page of ids.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>Names by subscriber id.</returns>
    Task<IReadOnlyDictionary<string, string>> NamesAsync(IReadOnlyCollection<string> subscriberIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// The ids of subscribers whose name contains <paramref name="text"/>, for the dashboard's search box. The default
    /// finds none, so the search matches subscriber ids only.
    /// </summary>
    /// <param name="text">What the reader typed.</param>
    /// <param name="limit">The most ids to return.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    /// <returns>Matching subscriber ids.</returns>
    Task<IReadOnlyCollection<string>> SearchAsync(string text, int limit, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyCollection<string>>([]);
}
