namespace MasonLab.Subscriptions.Hosting.SharedKernel.Enums;

/// <summary>What happened to a verified webhook delivery. Answer the provider with success for both.</summary>
public enum WebhookReceipt
{
    /// <summary>Stored and handed to the dispatcher.</summary>
    Accepted = 0,

    /// <summary>The same provider event was already stored: nothing was done.</summary>
    Duplicate = 1,
}
