using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Hosting.Application.Models;

/// <summary>What the processor tells the inbox when it finishes with a claimed delivery.</summary>
/// <param name="Outcome">The new outcome; <see cref="WebhookOutcome.Pending"/> for a retry.</param>
/// <param name="Error">Why it failed or did not match, if it did.</param>
/// <param name="NextAttemptAt">When a retry is due (UTC); set only for <see cref="WebhookOutcome.Pending"/>.</param>
public sealed record WebhookCompletion(WebhookOutcome Outcome, string? Error, DateTime? NextAttemptAt);
