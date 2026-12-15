namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>Why a provider's subscription state is applied, which decides how far it may move the subscription.</summary>
public enum ProviderSyncMode
{
    /// <summary>A delivered event: every transition it implies is applied.</summary>
    Event = 0,

    /// <summary>
    /// A periodic reconciliation: only what restores or keeps access is applied, so a provider outage or a stale read
    /// degrades access only through your own grace path. The rest is reported as drift.
    /// </summary>
    Reconciliation = 1,
}
