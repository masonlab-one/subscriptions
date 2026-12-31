namespace MasonLab.Subscriptions.Dashboard.Data.Models;

/// <summary>
/// One installed payment provider: whether it answers, what it serves and what it can do. <c>PausedUntil</c> is set
/// while the provider refused recently (calls to it wait until then); <c>Roles</c> lists CancelAndResume, ChangePlan,
/// Refund, Portal and Checkout as the provider implements them.
/// </summary>
internal sealed record ProviderView(
    string Name,
    DateTime? PausedUntil,
    string? PausedReason,
    int ActiveSubscriptions,
    DateTime? LastWebhookAt,
    int WebhooksToCheck,
    IReadOnlyList<string> Roles);
