namespace MasonLab.Subscriptions.Hosting.Application.Models;

/// <summary>What one sweep run did.</summary>
/// <param name="Claimed">Due subscriptions claimed.</param>
/// <param name="Acted">Those where an action or reminder was due.</param>
/// <param name="Refused">Those where the engine refused the due action (logged).</param>
/// <param name="Failed">Those that threw and were left for the next run.</param>
public sealed record SweepReport(int Claimed, int Acted, int Refused, int Failed);
