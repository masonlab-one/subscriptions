namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>Where a stored webhook delivery stands.</summary>
public enum WebhookOutcome
{
    /// <summary>Not processed yet, or waiting for a retry.</summary>
    Pending = 0,

    /// <summary>Applied to the subscription, invoice or payment it is about.</summary>
    Applied = 1,

    /// <summary>A kind of event the engine does not act on.</summary>
    Ignored = 2,

    /// <summary>No local subscription or payment matches it. Staff can replay it once the match exists.</summary>
    Unmatched = 3,

    /// <summary>Processing failed and the retries ran out, or the event can never apply. Staff can replay it.</summary>
    Failed = 4,
}
