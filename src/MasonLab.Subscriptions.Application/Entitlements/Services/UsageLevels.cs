using MasonLab.Subscriptions.SharedKernel.Enums;

namespace MasonLab.Subscriptions.Application.Entitlements.Services;

/// <summary>The usage level against a limit, such as the seats, at a warning share of the limit.</summary>
public static class UsageLevels
{
    /// <summary>The warning share used when none is given: 80%.</summary>
    public const int DefaultWarningPercent = 80;

    /// <summary>Normal with no limit; Reached at or past the limit; Warning from <paramref name="warningPercent"/> of it.</summary>
    public static UsageLevel Of(long used, long? limit, int warningPercent = DefaultWarningPercent)
    {
        if (limit is not { } cap || cap <= 0)
        {
            return UsageLevel.Normal;
        }

        if (used >= cap)
        {
            return UsageLevel.Reached;
        }

        // Compared in whole numbers, so 80% of 5 warns at 4 and never at 3.9.
        return used * 100 >= cap * warningPercent ? UsageLevel.Warning : UsageLevel.Normal;
    }

    /// <summary>True when going from <paramref name="before"/> to <paramref name="after"/> enters a higher level: the moment to alert.</summary>
    public static bool Rises(long before, long after, long? limit, int warningPercent = DefaultWarningPercent) =>
        Of(after, limit, warningPercent) > Of(before, limit, warningPercent);
}
