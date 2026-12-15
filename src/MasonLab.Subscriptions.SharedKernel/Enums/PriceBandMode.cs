namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>How a per-unit price's bands apply to the units bought.</summary>
public enum PriceBandMode
{
    /// <summary>Each unit is billed at the band it falls in, so the first units keep their band's amount.</summary>
    Graduated = 0,

    /// <summary>Every billed unit takes the amount of the band the whole quantity falls in.</summary>
    WholeQuantity = 1,
}
