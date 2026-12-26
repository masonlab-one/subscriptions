using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Hosting.Application.Models;

/// <summary>What applying one provider event did.</summary>
/// <param name="Outcome"><see cref="WebhookOutcome.Applied"/>, <see cref="WebhookOutcome.Ignored"/>, <see cref="WebhookOutcome.Unmatched"/> or <see cref="WebhookOutcome.Failed"/>.</param>
/// <param name="Message">A note for staff: why it was ignored, unmatched or failed.</param>
public sealed record WebhookApplyResult(WebhookOutcome Outcome, string? Message = null)
{
    /// <summary>The failure may pass on its own (a provider outage, a concurrent save), so it is retried.</summary>
    public bool Transient { get; init; }

    /// <summary>The earliest time a retry makes sense (UTC), such as a provider's Retry-After.</summary>
    public DateTime? RetryAt { get; init; }

    /// <summary>Applied.</summary>
    public static WebhookApplyResult Applied { get; } = new(WebhookOutcome.Applied);

    /// <summary>Nothing to do.</summary>
    /// <param name="message">Why.</param>
    /// <returns>The result.</returns>
    public static WebhookApplyResult Ignored(string message) => new(WebhookOutcome.Ignored, message);

    /// <summary>No local record matches yet; staff can replay it later.</summary>
    /// <param name="message">What was looked for.</param>
    /// <returns>The result.</returns>
    public static WebhookApplyResult Unmatched(string message) => new(WebhookOutcome.Unmatched, message);

    /// <summary>Failed for good: retrying the same event cannot help.</summary>
    /// <param name="message">Why.</param>
    /// <returns>The result.</returns>
    public static WebhookApplyResult Failed(string message) => new(WebhookOutcome.Failed, message);

    /// <summary>
    /// A refusal from the engine or a provider: <see cref="SubscriptionErrorCodes.ProviderUnavailable"/> is retried
    /// (after its <see cref="SubscriptionError.RetryAt"/>), anything else fails for good.
    /// </summary>
    /// <param name="error">The refusal.</param>
    /// <returns>The result.</returns>
    public static WebhookApplyResult From(SubscriptionError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(WebhookOutcome.Failed, $"{error.Code}: {error.Message}")
        {
            Transient = error.Code == SubscriptionErrorCodes.ProviderUnavailable,
            RetryAt = error.RetryAt,
        };
    }

    /// <summary>A failure worth retrying.</summary>
    /// <param name="message">Why.</param>
    /// <returns>The result.</returns>
    public static WebhookApplyResult Retry(string message) => new(WebhookOutcome.Failed, message) { Transient = true };
}
