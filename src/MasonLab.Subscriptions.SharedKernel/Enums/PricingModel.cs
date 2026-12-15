namespace MasonLab.Subscriptions.SharedKernel.Enums;

/// <summary>How a price turns a quantity into an amount.</summary>
public enum PricingModel
{
    /// <summary>One amount per period, whatever is used.</summary>
    Flat = 0,

    /// <summary>One amount per period for a fixed quantity (a step), which sets the plan's scaled limit.</summary>
    VolumeStep = 1,

    /// <summary>A base amount covering the included units, then a unit amount (or bands) for each unit bought beyond them.</summary>
    PerUnit = 2,

    /// <summary>One amount charged once; never a subscription's price.</summary>
    OneOff = 3,
}
