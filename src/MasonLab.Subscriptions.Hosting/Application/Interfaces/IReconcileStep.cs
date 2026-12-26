namespace MasonLab.Subscriptions.Hosting.Application.Interfaces;

/// <summary>Extra work for the daily reconciliation run, such as resending usage reports a provider never confirmed.</summary>
public interface IReconcileStep
{
    /// <summary>A short name for logs.</summary>
    string Name { get; }

    /// <summary>Runs the step. Must be safe to run twice.</summary>
    /// <param name="now">The run's time (UTC).</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>A task that completes when the step is done.</returns>
    Task RunAsync(DateTime now, CancellationToken cancellationToken = default);
}
