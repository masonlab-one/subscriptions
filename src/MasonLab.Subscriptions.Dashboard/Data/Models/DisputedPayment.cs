namespace MasonLab.Subscriptions.Dashboard.Data.Models;

/// <summary>A payment that the payer disputes, for the overview's list of things to look at.</summary>
internal sealed record DisputedPayment(Guid Id, string SubscriberId, string? Name, string Provider, decimal Amount, string Currency);
