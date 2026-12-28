using MasonLab.Subscriptions.Domain.Entities;

namespace MasonLab.Subscriptions.Application.Invoices.Models;

/// <summary>
/// The words manual billing writes on invoice lines, for an app that shows invoices in its own language. Each defaults
/// to the English text.
/// </summary>
public sealed record InvoiceTexts
{
    /// <summary>The English texts.</summary>
    public static InvoiceTexts English { get; } = new();

    /// <summary>The charge line for a period: from the plan, the price and the units billed (null unless per-unit).</summary>
    public Func<Plan, Price, int?, string> Charge { get; init; } = static (plan, price, _) => $"{plan.Name} ({price.Interval})";

    /// <summary>The charge line for units added mid-period: from the plan, the price and the units added.</summary>
    public Func<Plan, Price, int, string> AddedUnits { get; init; } =
        static (plan, price, added) => $"{plan.Name} ({price.Interval}): {added} more units";

    /// <summary>The label of an introductory discount on a charge line.</summary>
    public string IntroductoryPrice { get; init; } = "Introductory price";

    /// <summary>The line crediting the unused time of the previous plan.</summary>
    public string UnusedTimeCredit { get; init; } = "Unused time on the previous plan";

    /// <summary>The line taking account credit off.</summary>
    public string AccountCredit { get; init; } = "Account credit";
}
