namespace MasonLab.Subscriptions.Application.Providers.Models;

/// <summary>A webhook delivery as received, before its signature is checked: its headers and raw body.</summary>
/// <param name="Headers">The request headers; names are matched case-insensitively.</param>
/// <param name="Body">The raw request body, exactly as received.</param>
public sealed record PaymentWebhookDelivery(IReadOnlyDictionary<string, string> Headers, ReadOnlyMemory<byte> Body);
