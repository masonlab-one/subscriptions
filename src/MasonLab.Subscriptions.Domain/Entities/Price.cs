using MasonLab.SharedKernel.Entities.Extensions;
using MasonLab.SharedKernel.Entities.Models;
using MasonLab.Subscriptions.Domain.ValueObjects;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Domain.Entities;

/// <summary>
/// What a plan costs in one currency and interval. The amount never changes once created: a new amount is a new price,
/// and the old one is archived, so existing subscriptions keep what they agreed to.
/// </summary>
public sealed class Price : Entity
{
    /// <summary>The longest id a payment provider gives a price or product.</summary>
    public const int MaxProviderPriceIdLength = 128;

    /// <summary>The most bands one per-unit price takes.</summary>
    public const int MaxBands = 20;

    private Dictionary<string, string> _providerPriceIds = new(StringComparer.Ordinal);
    private Dictionary<string, string> _introProviderDiscountIds = new(StringComparer.Ordinal);
    private List<PriceBand> _bands = [];

    private Price(Guid planId, string currency, BillingInterval interval, decimal amount)
    {
        PlanId = planId;
        Currency = currency;
        Interval = interval;
        Amount = amount;
    }

    /// <summary>The plan the price belongs to.</summary>
    public Guid PlanId { get; private set; }

    /// <summary>The ISO 4217 currency code, upper case.</summary>
    public string Currency { get; private set; }

    /// <summary>How often the price bills.</summary>
    public BillingInterval Interval { get; private set; }

    /// <summary>The amount per period; the base amount of a per-unit price.</summary>
    public decimal Amount { get; private set; }

    /// <summary>True once archived: existing subscriptions keep it, new ones cannot choose it.</summary>
    public bool IsArchived { get; private set; }

    /// <summary>The price's id at each payment provider, keyed by provider name (<see cref="PaymentProviders"/>).</summary>
    public IReadOnlyDictionary<string, string> ProviderPriceIds => _providerPriceIds;

    /// <summary>
    /// The amount the first <see cref="IntroPeriods"/> periods bill instead of <see cref="Amount"/>, for a subscriber that
    /// never had the plan; null for none. A subscription keeps the terms it started with when they change.
    /// </summary>
    public decimal? IntroAmount { get; private set; }

    /// <summary>How many billing periods <see cref="IntroAmount"/> bills; null when there is no introductory price.</summary>
    public int? IntroPeriods { get; private set; }

    /// <summary>The introductory price's discount id at each payment provider, keyed by provider name.</summary>
    public IReadOnlyDictionary<string, string> IntroProviderDiscountIds => _introProviderDiscountIds;

    /// <summary>True when new subscribers who never had the plan start on <see cref="IntroAmount"/>.</summary>
    public bool HasIntro => IntroAmount is not null && IntroPeriods is > 0;

    /// <summary>How the price turns a quantity into an amount.</summary>
    public PricingModel PricingModel { get; private set; }

    /// <summary>A volume step's quantity, which sets the plan's scaled limit; null for any other model.</summary>
    public long? Quantity { get; private set; }

    /// <summary>A per-unit price's amount for each unit beyond <see cref="IncludedUnits"/>, when it has no bands.</summary>
    public decimal? UnitAmount { get; private set; }

    /// <summary>The units <see cref="Amount"/> covers on a per-unit price.</summary>
    public int? IncludedUnits { get; private set; }

    /// <summary>The fewest units a per-unit subscription holds; null for one.</summary>
    public int? MinUnits { get; private set; }

    /// <summary>The most units a per-unit subscription holds; null for no limit.</summary>
    public int? MaxUnits { get; private set; }

    /// <summary>How <see cref="Bands"/> apply; set exactly when the price has bands.</summary>
    public PriceBandMode? BandMode { get; private set; }

    /// <summary>A per-unit price's bands, from the first unit beyond the included ones; empty for one unit amount.</summary>
    public IReadOnlyList<PriceBand> Bands => _bands;

    /// <summary>True when the price's amount follows a quantity the subscription holds.</summary>
    public bool IsPerUnit => PricingModel == PricingModel.PerUnit;

    /// <summary>True when the price is bought once and never bills a subscription.</summary>
    public bool IsOneOff => PricingModel == PricingModel.OneOff;

    /// <summary>The interval a subscription on this price renews at, or <see langword="null"/> for a one-off price.</summary>
    public BillingInterval? BillsEvery => IsOneOff ? null : Interval;

    /// <summary>The quantity a subscription on this price holds when it names none: a per-unit price's fewest units, else none.</summary>
    public int? DefaultQuantity => IsPerUnit ? Math.Max(MinUnits ?? 1, 1) : null;

    /// <summary>A flat price: <paramref name="amount"/> per <paramref name="interval"/>, or the error naming the term it refuses.</summary>
    public static Result<Price> Create(Guid planId, string currency, BillingInterval interval, decimal amount, Guid? id = null)
    {
        if (CheckTerms(currency, amount, interval) is { } refused)
        {
            return Result.Failure<Price>(refused);
        }

        return Result.Success(new Price(planId, currency.ToUpperInvariant(), interval, amount).WithId(id));
    }

    /// <summary>A volume step: <paramref name="amount"/> per period for <paramref name="quantity"/> units of the plan's scale.</summary>
    public static Result<Price> CreateStep(
        Guid planId, string currency, BillingInterval interval, decimal amount, long quantity, Guid? id = null)
    {
        if (quantity < 1)
        {
            return Result.Failure<Price>(SubscriptionError.Validation("A volume step is at least one unit.", nameof(Quantity)));
        }

        var created = Create(planId, currency, interval, amount, id);
        if (created.Value is { } price)
        {
            (price.PricingModel, price.Quantity) = (PricingModel.VolumeStep, quantity);
        }

        return created;
    }

    /// <summary>A one-off price: <paramref name="amount"/> charged once. It never bills a subscription.</summary>
    public static Result<Price> CreateOneOff(Guid planId, string currency, decimal amount, Guid? id = null)
    {
        var created = Create(planId, currency, BillingInterval.Monthly, amount, id);
        if (created.Value is { } price)
        {
            price.PricingModel = PricingModel.OneOff;
        }

        return created;
    }

    /// <summary>
    /// A per-unit price: <paramref name="baseAmount"/> per period covering the included units, then each unit bought beyond
    /// them at the unit amount or its band; or the error naming the term it refuses.
    /// </summary>
    public static Result<Price> CreatePerUnit(
        Guid planId, string currency, BillingInterval interval, decimal baseAmount, PriceUnitTerms terms, Guid? id = null)
    {
        ArgumentNullException.ThrowIfNull(terms);
        if (CheckUnitTerms(terms) is { } refused)
        {
            return Result.Failure<Price>(refused);
        }

        var created = Create(planId, currency, interval, baseAmount, id);
        if (created.Value is not { } price)
        {
            return created;
        }

        price.PricingModel = PricingModel.PerUnit;
        price.UnitAmount = terms.Bands.Count == 0 ? terms.UnitAmount : null;
        price.IncludedUnits = terms.IncludedUnits;
        price.MinUnits = terms.MinUnits;
        price.MaxUnits = terms.MaxUnits;
        price.BandMode = terms.Bands.Count == 0 ? null : terms.BandMode;
        price._bands = [.. terms.Bands];
        return created;
    }

    /// <summary>
    /// The most whole <paramref name="interval"/> periods within <paramref name="maxMonths"/>, never below one: a discount
    /// limited in months, counted in a price's periods (36 months is 36 monthly periods or 3 yearly ones).
    /// </summary>
    public static int MaxPeriodsWithin(int maxMonths, BillingInterval interval) => Math.Max(1, maxMonths / MonthsIn(interval));

    /// <summary>How many months one <paramref name="interval"/> period runs.</summary>
    public static int MonthsIn(BillingInterval interval) => interval == BillingInterval.Yearly ? 12 : 1;

    /// <summary>Archives the price: subscriptions on it keep it, new ones cannot choose it.</summary>
    public void Archive() => IsArchived = true;

    /// <summary>Why <paramref name="quantity"/> is not a quantity of this per-unit price; null when it is (any other price takes none).</summary>
    public SubscriptionError? CheckQuantity(int? quantity)
    {
        if (!IsPerUnit)
        {
            return quantity is null ? null : SubscriptionError.Validation("Only a per-unit price takes a quantity.", nameof(Quantity));
        }

        var (least, most) = (Math.Max(MinUnits ?? 1, 1), MaxUnits);
        if (quantity is { } units && units >= least && (most is null || units <= most))
        {
            return null;
        }

        var message = most is { } top ? $"Choose between {least} and {top} units." : $"Choose at least {least} units.";
        return SubscriptionError.Validation(message, nameof(Quantity));
    }

    /// <summary>
    /// What one period bills at <paramref name="quantity"/>: the amount for a flat price or a step, else the base amount
    /// plus each unit beyond the included ones at its band (graduated) or at the band the whole quantity falls in. Unrounded.
    /// </summary>
    public PriceQuote Quote(int? quantity)
    {
        var units = quantity ?? DefaultQuantity ?? 1;
        if (!IsPerUnit)
        {
            return new PriceQuote(units, Amount, [], Amount);
        }

        var included = IncludedUnits ?? 0;
        var billable = Math.Max(0, units - included);
        List<PriceQuoteLine> lines = [];
        if (billable > 0 && _bands.Count == 0)
        {
            lines.Add(new PriceQuoteLine(included + 1, billable, UnitAmount ?? 0m, billable * (UnitAmount ?? 0m)));
        }
        else if (billable > 0 && BandMode == PriceBandMode.WholeQuantity)
        {
            var band = _bands.OrderBy(b => b.FromUnits).Last(b => b.FromUnits <= units);
            lines.Add(new PriceQuoteLine(band.FromUnits, billable, band.UnitAmount, billable * band.UnitAmount));
        }
        else if (billable > 0)
        {
            var ordered = _bands.OrderBy(b => b.FromUnits).ToList();
            for (var i = 0; i < ordered.Count && ordered[i].FromUnits <= units; i++)
            {
                var last = i + 1 < ordered.Count ? Math.Min(units, ordered[i + 1].FromUnits - 1) : units;
                var count = last - ordered[i].FromUnits + 1;
                lines.Add(new PriceQuoteLine(ordered[i].FromUnits, count, ordered[i].UnitAmount, count * ordered[i].UnitAmount));
            }
        }

        return new PriceQuote(units, Amount, lines, Amount + lines.Sum(l => l.Amount));
    }

    /// <summary>
    /// The units a subscription moving to this price holds: <paramref name="quantity"/> within its fewest and most, the
    /// fewest without one; null unless per-unit.
    /// </summary>
    public int? FitQuantity(int? quantity)
    {
        if (DefaultQuantity is not { } least)
        {
            return null;
        }

        var units = Math.Max(quantity ?? least, least);
        return MaxUnits is { } most ? Math.Min(units, most) : units;
    }

    /// <summary>What one period bills at <paramref name="quantity"/>, unrounded: the quote's total.</summary>
    public decimal AmountFor(int? quantity) => IsPerUnit ? Quote(quantity).Amount : Amount;

    /// <summary>The most introductory periods this price takes when a discount may run <paramref name="maxMonths"/>.</summary>
    public int MaxIntroPeriods(int maxMonths) => MaxPeriodsWithin(maxMonths, Interval);

    /// <summary>
    /// Sets the introductory price: <paramref name="amount"/> below <see cref="Amount"/> for 1 to
    /// <see cref="MaxIntroPeriods"/> periods within <paramref name="maxMonths"/>; a null amount and periods clear it.
    /// </summary>
    public SubscriptionError? SetIntro(
        decimal? amount, int? periods, int maxMonths, IReadOnlyDictionary<string, string>? providerDiscountIds = null)
    {
        if (amount is null && periods is null)
        {
            IntroAmount = null;
            IntroPeriods = null;
            _introProviderDiscountIds = new(StringComparer.Ordinal);
            return null;
        }

        if (IsOneOff)
        {
            return SubscriptionError.Validation("A one-off price is one amount, with no introductory price.", nameof(IntroAmount));
        }

        if (amount is not { } intro || intro < 0 || intro >= Amount || periods is not { } count || count < 1 || count > MaxIntroPeriods(maxMonths))
        {
            // Named on the periods when only they are wrong, so a form shows the limit beside them.
            var field = amount is { } a && a >= 0 && a < Amount && periods is not null ? nameof(IntroPeriods) : nameof(IntroAmount);
            return SubscriptionError.Validation(IntroRefusal(maxMonths), field);
        }

        if (NormalizeProviderIds(providerDiscountIds ?? new Dictionary<string, string>()) is not { } ids)
        {
            return ProviderIdsRefused();
        }

        IntroAmount = intro;
        IntroPeriods = periods;
        _introProviderDiscountIds = ids;
        return null;
    }

    /// <summary>
    /// Replaces the price's id at each payment provider: keys are provider names other than
    /// <see cref="PaymentProviders.Manual"/>, values are 1 to <see cref="MaxProviderPriceIdLength"/> characters.
    /// </summary>
    public SubscriptionError? SetProviderPriceIds(IReadOnlyDictionary<string, string> providerPriceIds)
    {
        ArgumentNullException.ThrowIfNull(providerPriceIds);
        if (NormalizeProviderIds(providerPriceIds) is not { } ids)
        {
            return ProviderIdsRefused();
        }

        _providerPriceIds = ids;
        return null;
    }

    private static Dictionary<string, string>? NormalizeProviderIds(IReadOnlyDictionary<string, string> providerIds)
    {
        Dictionary<string, string> ids = new(StringComparer.Ordinal);
        foreach (var (provider, id) in providerIds)
        {
            if (!PaymentProviders.IsValidName(provider)
                || provider == PaymentProviders.Manual
                || string.IsNullOrWhiteSpace(id)
                || id.Trim().Length > MaxProviderPriceIdLength)
            {
                return null;
            }

            ids[provider] = id.Trim();
        }

        return ids;
    }

    private static SubscriptionError ProviderIdsRefused() =>
        SubscriptionError.Validation(
            $"A provider id is keyed by an online payment provider's name and is 1 to {MaxProviderPriceIdLength} characters.");

    private static SubscriptionError? CheckTerms(string currency, decimal amount, BillingInterval interval)
    {
        if (currency is not { Length: 3 } || !currency.All(char.IsAsciiLetter))
        {
            return SubscriptionError.Validation("A currency is a three-letter ISO 4217 code.", nameof(Currency));
        }

        if (!Enum.IsDefined(interval))
        {
            return SubscriptionError.Validation("The interval is Monthly or Yearly.", nameof(Interval));
        }

        return amount < 0 ? SubscriptionError.Validation("A price's amount cannot be negative.", nameof(Amount)) : null;
    }

    // Either one unit amount or bands, never both; bands start right after the included units and rise.
    private static SubscriptionError? CheckUnitTerms(PriceUnitTerms terms)
    {
        if (terms.IncludedUnits < 0 || terms.MinUnits is < 1 || terms.MaxUnits is < 1 || terms.MaxUnits < terms.MinUnits)
        {
            return SubscriptionError.Validation(
                "Included units are zero or more; the fewest and most units are at least one, the most no fewer than the fewest.");
        }

        if (terms.Bands.Count == 0)
        {
            return terms.UnitAmount is >= 0 && terms.BandMode is null
                ? null
                : SubscriptionError.Validation("A per-unit price has a unit amount of zero or more, or bands with a band mode.");
        }

        if (terms.UnitAmount is not null || terms.BandMode is null || terms.Bands.Count > MaxBands)
        {
            return SubscriptionError.Validation($"A per-unit price with bands has a band mode, no single unit amount and at most {MaxBands} bands.");
        }

        var first = terms.IncludedUnits + 1;
        if (terms.Bands[0].FromUnits != first)
        {
            return SubscriptionError.Validation($"The first band starts at unit {first}, right after the included units.");
        }

        for (var i = 0; i < terms.Bands.Count; i++)
        {
            if (terms.Bands[i].UnitAmount < 0 || (i > 0 && terms.Bands[i].FromUnits <= terms.Bands[i - 1].FromUnits))
            {
                return SubscriptionError.Validation("Each band starts after the one before it, at a unit amount of zero or more.");
            }
        }

        return null;
    }

    private string IntroRefusal(int maxMonths)
    {
        var (most, interval) = (MaxIntroPeriods(maxMonths), Interval == BillingInterval.Yearly ? "yearly" : "monthly");
        var lasts = most == 1 ? $"1 {interval} period" : $"1 to {most} {interval} periods";
        return $"An introductory price is below the regular amount and lasts {lasts}: a discount runs {maxMonths} months at most.";
    }
}
