namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>Where a received payment stands.</summary>
public enum PaymentStatus
{
    /// <summary>Received and counted.</summary>
    Received = 0,

    /// <summary>The payer disputed it with their bank.</summary>
    Disputed = 1,
}
