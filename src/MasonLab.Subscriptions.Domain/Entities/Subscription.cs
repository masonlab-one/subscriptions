using MasonLab.SharedKernel.Entities.Models;
using MasonLab.Subscriptions.Domain.Events;
using MasonLab.Subscriptions.SharedKernel.Constants;
using MasonLab.Subscriptions.SharedKernel.Enums;
using MasonLab.Subscriptions.SharedKernel.Results;

namespace MasonLab.Subscriptions.Domain.Entities;

/// <summary>
/// A subscriber's subscription, one object for its whole life. <see cref="State"/> moves only through the methods below,
/// each bumping <see cref="EntitlementVersion"/>; a transition the state machine has no edge for returns a
/// <see cref="SubscriptionErrorCodes.Conflict"/> error and changes nothing.
/// </summary>
/// <remarks>
/// Every instant is UTC. The object does no I/O: store it however you like. Each successful transition raises a domain
/// event from <c>MasonLab.Subscriptions.Domain.Events</c> into <c>DomainEvents</c>; dispatch and clear them after saving.
/// </remarks>
public sealed class Subscription : AggregateEntity
{
    private static readonly SubscriptionState[] IncompleteOnly = [SubscriptionState.Incomplete];

    private static readonly SubscriptionState[] ActivatableFrom =
        [SubscriptionState.Incomplete, SubscriptionState.Trialing, SubscriptionState.Grace];

    private static readonly SubscriptionState[] ActiveOnly = [SubscriptionState.Active];

    private static readonly SubscriptionState[] PastDueOnly = [SubscriptionState.PastDue];

    private static readonly SubscriptionState[] SchedulableFrom =
        [SubscriptionState.Active, SubscriptionState.PastDue, SubscriptionState.Grace, SubscriptionState.Locked];

    private static readonly SubscriptionState[] GraceableFrom = [SubscriptionState.Trialing, SubscriptionState.PastDue];

    private static readonly SubscriptionState[] GraceOnly = [SubscriptionState.Grace];

    private static readonly SubscriptionState[] ContractLockableFrom =
        [SubscriptionState.Active, SubscriptionState.PastDue, SubscriptionState.Grace];

    private static readonly SubscriptionState[] LockedOnly = [SubscriptionState.Locked];

    private static readonly SubscriptionState[] EndableFrom =
        [SubscriptionState.Incomplete, SubscriptionState.Trialing, SubscriptionState.Active, SubscriptionState.PastDue, SubscriptionState.Grace];

    private static readonly SubscriptionState[] NoState = [];

    private List<Guid> _plansHeld;

    // For a persistence mapper (EF Core): every property is set from storage.
    private Subscription()
    {
        SubscriberId = string.Empty;
        Provider = PaymentProviders.Manual;
        _plansHeld = [];
    }

    /// <summary>
    /// A new, Incomplete subscription of <paramref name="subscriberId"/> to <paramref name="planId"/>, billed at
    /// <paramref name="priceId"/> (null for a free or contract plan) and collected by <paramref name="provider"/>.
    /// </summary>
    /// <param name="subscriberId">Who holds it: your organization, tenant, team or user id, as text.</param>
    /// <param name="planId">The plan subscribed to.</param>
    /// <param name="priceId">The price billed; null for a free or contract plan billed outside the price list.</param>
    /// <param name="provider">Who collects its payments, a <see cref="PaymentProviders"/> name; Manual by default.</param>
    /// <param name="id">The subscription's id; a new time-ordered (version 7) one when null.</param>
    /// <exception cref="ArgumentException">The subscriber id is empty, or the provider name is not valid.</exception>
    public Subscription(string subscriberId, Guid planId, Guid? priceId, string provider = PaymentProviders.Manual, Guid? id = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriberId);
        if (!PaymentProviders.IsValidName(provider))
        {
            throw new ArgumentException("The provider is a payment provider name.", nameof(provider));
        }

        if (id is { } given)
        {
            Id = given;
        }

        SubscriberId = subscriberId;
        PlanId = planId;
        PriceId = priceId;
        Provider = provider;
        _plansHeld = [planId];
    }

    /// <summary>Who holds the subscription: your organization, tenant, team or user id.</summary>
    public string SubscriberId { get; private set; }

    /// <summary>The plan subscribed to.</summary>
    public Guid PlanId { get; private set; }

    /// <summary>The price billed; null for a free or contract plan billed outside the price list.</summary>
    public Guid? PriceId { get; private set; }

    /// <summary>The price the next renewal moves to (a downgrade, or an upgrade left for the renewal); null when none is scheduled.</summary>
    public Guid? PendingPriceId { get; private set; }

    /// <summary>The units a per-unit price bills and allows (such as seats); null on any other price.</summary>
    public int? Quantity { get; private set; }

    /// <summary>The units the next renewal moves to (fewer units wait for it); null when none is scheduled.</summary>
    public int? PendingQuantity { get; private set; }

    /// <summary>Who collects the payments: a <see cref="PaymentProviders"/> name.</summary>
    public string Provider { get; private set; }

    /// <summary>Where the subscription is in its state machine.</summary>
    public SubscriptionState State { get; private set; } = SubscriptionState.Incomplete;

    /// <summary>The status the provider would report for <see cref="State"/>.</summary>
    public ProviderStatus ProviderStatus { get; private set; } = ProviderStatus.Incomplete;

    /// <summary>Full for Trialing, Active (canceling or not) and PastDue; Grace for Grace; Locked otherwise.</summary>
    public AccessState AccessState { get; private set; } = AccessState.Locked;

    /// <summary>Bumped on every change, so a cached entitlement set can tell it is stale.</summary>
    public int EntitlementVersion { get; private set; }

    /// <summary>The billing cycle, advanced by every activation, unlock and renewal; invoices key on it.</summary>
    public int CycleId { get; private set; }

    /// <summary>When the current period (or trial) started.</summary>
    public DateTime PeriodStart { get; private set; }

    /// <summary>When the current period (or trial) ends.</summary>
    public DateTime PeriodEnd { get; private set; }

    /// <summary>
    /// The instant the billing cycle counts from: every renewal ends a whole number of intervals after it, clamped to a
    /// short month's last day (31 January, 28 February, 31 March). Set when a cycle restarts; null before the first.
    /// </summary>
    public DateTime? BillingAnchor { get; private set; }

    /// <summary>When a time-driven sweep next looks at this subscription (see <c>SubscriptionSchedule</c>).</summary>
    public DateTime RenewalAt { get; private set; }

    /// <summary>Set on an Active subscription that ends, and locks, at its period end.</summary>
    public bool CancelAtPeriodEnd { get; private set; }

    /// <summary>Why the subscriber canceled; null when they gave no reason, or after an undo.</summary>
    public CancellationReason? CancellationReason { get; private set; }

    /// <summary>The subscriber's words with the cancellation, trimmed; null when none were given, or after an undo.</summary>
    public string? CancellationNote { get; private set; }

    /// <summary>When the latest cancellation was requested; null before any, or after an undo.</summary>
    public DateTime? CancelRequestedAt { get; private set; }

    /// <summary>When a contract subscription's term ends; null for a self-serve one.</summary>
    public DateTime? ContractTermEnd { get; private set; }

    /// <summary>When the grace period ends, while in Grace.</summary>
    public DateTime? GraceEndsAt { get; private set; }

    /// <summary>The provider's id for the subscription; null while billed manually.</summary>
    public string? ProviderSubscriptionId { get; private set; }

    /// <summary>The provider's id for the subscriber; null while billed manually.</summary>
    public string? ProviderCustomerId { get; private set; }

    /// <summary>When the provider last changed its subscription, as applied here; an older report changes nothing.</summary>
    public DateTime? ProviderModifiedAt { get; private set; }

    /// <summary>Every plan the subscription was ever on, trials and lapsed periods included: none of them grants an introductory price again.</summary>
    public IReadOnlyList<Guid> PlansHeld => _plansHeld;

    /// <summary>The price whose introductory terms the subscription was granted; null when it was granted none.</summary>
    public Guid? IntroPriceId { get; private set; }

    /// <summary>The introductory amount granted, kept as it was when the price's terms later change.</summary>
    public decimal? IntroAmount { get; private set; }

    /// <summary>How many billing periods the introductory amount was granted for.</summary>
    public int IntroPeriods { get; private set; }

    /// <summary>How many of them were billed; a forfeited introduction counts as used up.</summary>
    public int IntroPeriodsUsed { get; private set; }

    /// <summary>True while a billed period still takes the introductory amount.</summary>
    public bool HasIntroLeft => IntroAmount is not null && IntroPeriodsUsed < IntroPeriods;

    /// <summary>
    /// The billing interval of the price the introductory terms were granted on; null when none were granted, or when
    /// they were granted before this was kept (such terms follow only their own price).
    /// </summary>
    public BillingInterval? IntroInterval { get; private set; }

    /// <summary>The ISO 4217 currency of the price the introductory terms were granted on; null as for <see cref="IntroInterval"/>.</summary>
    public string? IntroCurrency { get; private set; }

    /// <summary>The access a state grants: Full for Trialing, Active (canceling or not) and PastDue, Grace for Grace, else Locked.</summary>
    public static AccessState AccessFor(SubscriptionState state) => state switch
    {
        SubscriptionState.Trialing or SubscriptionState.Active or SubscriptionState.PastDue => AccessState.Full,
        SubscriptionState.Grace => AccessState.Grace,
        _ => AccessState.Locked,
    };

    /// <summary>Incomplete to Trialing, until <paramref name="trialEndsAt"/>.</summary>
    public SubscriptionError? StartTrial(DateTime start, DateTime trialEndsAt)
    {
        var refused = RequireOrdered(start, trialEndsAt) ?? Move(IncompleteOnly, SubscriptionState.Trialing, ProviderStatus.Trialing);
        if (refused is not null)
        {
            return refused;
        }

        SetPeriod(start, trialEndsAt);
        RaiseDomainEvent(new SubscriptionTrialStarted(Id, SubscriberId, trialEndsAt));
        return null;
    }

    /// <summary>Incomplete, Trialing or Grace to Active, on a payment or by an operator, starting a new cycle.</summary>
    public SubscriptionError? Activate(DateTime periodStart, DateTime periodEnd)
    {
        var previous = State;
        var lapsed = previous == SubscriptionState.Grace;
        var refused = RequireOrdered(periodStart, periodEnd) ?? Move(ActivatableFrom, SubscriptionState.Active, ProviderStatus.Active);
        if (refused is not null)
        {
            return refused;
        }

        // A lapsed subscription paid again starts a new term, like an unlock, without the cancellation it lapsed with.
        if (lapsed)
        {
            CancelAtPeriodEnd = false;
        }

        StartCycle(periodStart, periodEnd, restart: true);
        RaiseDomainEvent(new SubscriptionActivated(Id, SubscriberId, previous, CycleId));
        return null;
    }

    /// <summary>Active to PastDue: a renewal payment failed.</summary>
    public SubscriptionError? MarkPastDue()
    {
        if (Move(ActiveOnly, SubscriptionState.PastDue, ProviderStatus.PastDue) is { } refused)
        {
            return refused;
        }

        RaiseDomainEvent(new SubscriptionPastDue(Id, SubscriberId));
        return null;
    }

    /// <summary>PastDue to Active: the retried payment succeeded.</summary>
    public SubscriptionError? Recover()
    {
        if (Move(PastDueOnly, SubscriptionState.Active, ProviderStatus.Active) is { } refused)
        {
            return refused;
        }

        RaiseDomainEvent(new SubscriptionRecovered(Id, SubscriberId));
        return null;
    }

    /// <summary>Trialing (the trial ended unpaid) or PastDue (retries ran out) to Grace, until <paramref name="graceEndsAt"/>.</summary>
    public SubscriptionError? EnterGrace(DateTime graceEndsAt)
    {
        var previous = State;
        if (Move(GraceableFrom, SubscriptionState.Grace, ProviderStatus.Unpaid) is { } refused)
        {
            return refused;
        }

        GraceEndsAt = graceEndsAt;
        RaiseDomainEvent(new SubscriptionGraceEntered(Id, SubscriberId, previous, graceEndsAt));
        return null;
    }

    /// <summary>
    /// To Locked: from Grace when it ends, from a canceling Active one at its period end, or from Active, PastDue or
    /// Grace when its contract term ends or the payer wins a dispute.
    /// </summary>
    public SubscriptionError? Lock(LockReason reason)
    {
        var allowedFrom = reason switch
        {
            LockReason.GraceEnded => GraceOnly,
            LockReason.CanceledAtPeriodEnd => CancelAtPeriodEnd ? ActiveOnly : NoState,
            LockReason.ContractTermEnded => ContractTermEnd is null ? NoState : ContractLockableFrom,
            LockReason.DisputeLost => ContractLockableFrom,

            // An undefined reason names no edge, so it is refused like any absent one.
            _ => NoState,
        };
        var providerStatus = reason switch
        {
            LockReason.GraceEnded => ProviderStatus.Unpaid,

            // The provider may still bill it; the lock is the app's own decision.
            LockReason.DisputeLost => ProviderStatus,
            _ => ProviderStatus.Canceled,
        };

        var previous = State;
        var refused = Move(allowedFrom, SubscriptionState.Locked, providerStatus);
        if (refused is null)
        {
            // A lapsed subscription comes back on full prices: its introduction ended with it.
            ForfeitIntro();
            RaiseDomainEvent(new SubscriptionLocked(Id, SubscriberId, previous, reason));
        }

        return refused;
    }

    /// <summary>
    /// To Locked from any other state when the subscriber is removed: canceled at the provider, with no cancellation,
    /// scheduled change or introductory price left pending. Keep the object for the books.
    /// </summary>
    public SubscriptionError? End()
    {
        var previous = State;
        if (Move(EndableFrom, SubscriptionState.Locked, ProviderStatus.Canceled) is { } refused)
        {
            return refused;
        }

        CancelAtPeriodEnd = false;
        PendingPriceId = null;
        PendingQuantity = null;
        ForfeitIntro();
        RaiseDomainEvent(new SubscriptionEnded(Id, SubscriberId, previous));
        return null;
    }

    /// <summary>Locked to Active, on a payment or by an operator, starting a new cycle without a pending cancellation.</summary>
    public SubscriptionError? Unlock(DateTime periodStart, DateTime periodEnd)
    {
        var refused = RequireOrdered(periodStart, periodEnd) ?? Move(LockedOnly, SubscriptionState.Active, ProviderStatus.Active);
        if (refused is not null)
        {
            return refused;
        }

        CancelAtPeriodEnd = false;
        StartCycle(periodStart, periodEnd, restart: true);
        RaiseDomainEvent(new SubscriptionUnlocked(Id, SubscriberId, CycleId));
        return null;
    }

    /// <summary>
    /// Sets <see cref="CancelAtPeriodEnd"/> on an Active subscription, with the subscriber's reason and note if they gave
    /// them (a note alone counts as Other); access stays Full until the period ends. An Incomplete one has no paid period
    /// to run out, so it ends at once, as <see cref="End"/> does.
    /// </summary>
    public SubscriptionError? Cancel(DateTime requestedAt, CancellationReason? reason = null, string? note = null)
    {
        var text = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (State == SubscriptionState.Incomplete)
        {
            if (End() is { } notEnded)
            {
                return notEnded;
            }

            RecordCancellation(requestedAt, reason, text);
            return null;
        }

        if (RequireActive(cancelling: false) is { } refused)
        {
            return refused;
        }

        CancelAtPeriodEnd = true;
        RecordCancellation(requestedAt, reason, text);
        PendingPriceId = null;
        PendingQuantity = null;
        EntitlementVersion++;
        RaiseDomainEvent(new SubscriptionCancelScheduled(Id, SubscriberId, PeriodEnd));
        return null;
    }

    /// <summary>Clears a pending cancellation, its reason and note with it.</summary>
    public SubscriptionError? UndoCancel()
    {
        if (RequireActive(cancelling: true) is { } refused)
        {
            return refused;
        }

        CancelAtPeriodEnd = false;
        CancellationReason = null;
        CancellationNote = null;
        CancelRequestedAt = null;
        EntitlementVersion++;
        RaiseDomainEvent(new SubscriptionCancelUndone(Id, SubscriberId));
        return null;
    }

    /// <summary>Bumps <see cref="EntitlementVersion"/> for an entitlement change outside the state machine, such as an add-on starting or ending.</summary>
    public void TouchEntitlements() => EntitlementVersion++;

    /// <summary>Advances an Active, non-canceling subscription to its next period, ending at <paramref name="periodEnd"/>.</summary>
    public SubscriptionError? Renew(DateTime periodEnd)
    {
        if ((RequireActive(cancelling: false) ?? RequireOrdered(PeriodEnd, periodEnd)) is { } refused)
        {
            return refused;
        }

        var periodStart = PeriodEnd;
        StartCycle(periodStart, periodEnd, restart: false);
        EntitlementVersion++;
        RaiseDomainEvent(new SubscriptionRenewed(Id, SubscriberId, CycleId, periodStart, periodEnd));
        return null;
    }

    /// <summary>
    /// Restarts an Active subscription's cycle on a paid upgrade, from <paramref name="periodStart"/>; a pending
    /// cancellation is withdrawn, since the subscriber paid for the new period.
    /// </summary>
    public SubscriptionError? RestartCycle(DateTime periodStart, DateTime periodEnd)
    {
        var refused = RequireOrdered(periodStart, periodEnd) ?? Move(ActiveOnly, SubscriptionState.Active, ProviderStatus.Active);
        if (refused is not null)
        {
            return refused;
        }

        CancelAtPeriodEnd = false;
        StartCycle(periodStart, periodEnd, restart: true);
        RaiseDomainEvent(new SubscriptionCycleRestarted(Id, SubscriberId, CycleId, periodStart, periodEnd));
        return null;
    }

    /// <summary>Moves a trial's end out to <paramref name="trialEndsAt"/>; only a Trialing subscription has one.</summary>
    public SubscriptionError? ExtendTrial(DateTime trialEndsAt)
    {
        if (State != SubscriptionState.Trialing)
        {
            return Refused(SubscriptionState.Trialing);
        }

        if (RequireOrdered(PeriodEnd, trialEndsAt) is { } refused)
        {
            return refused;
        }

        SetPeriod(PeriodStart, trialEndsAt);
        EntitlementVersion++;
        RaiseDomainEvent(new SubscriptionTrialExtended(Id, SubscriberId, trialEndsAt));
        return null;
    }

    /// <summary>Sets or clears when a contract subscription's term ends; a contract can then lock at its term end.</summary>
    public void SetContractTerm(DateTime? termEnd)
    {
        ContractTermEnd = termEnd;
        EntitlementVersion++;
    }

    /// <summary>When the sweep next looks at the subscription. Bookkeeping only: the state and the entitlements are unchanged.</summary>
    public void ScheduleReview(DateTime at) => RenewalAt = at;

    /// <summary>
    /// Moves to another plan or price in any state, superseding a scheduled change; true when a never-held plan granted
    /// <paramref name="price"/>'s introductory terms. A per-unit price holds <paramref name="quantity"/> units.
    /// </summary>
    /// <param name="planId">The plan moved to.</param>
    /// <param name="price">The price moved to; null for a free or contract plan.</param>
    /// <param name="quantity">The units held on a per-unit price; the current units, fitted to the price, when null.</param>
    public bool ChangePlan(Guid planId, Price? price, int? quantity = null)
    {
        if (price is not null && price.PlanId != planId)
        {
            throw new ArgumentException("The price belongs to another plan.", nameof(price));
        }

        var eligible = IsIntroEligible(planId);
        var previousPlanId = PlanId;
        var previousPriceId = PriceId;

        // Leaving the plan forfeits what is left of its introductory price; coming back never grants another.
        if (planId != PlanId)
        {
            ForfeitIntro();
        }

        if (!_plansHeld.Contains(planId))
        {
            // A new list, so a change tracker that compares references sees it.
            _plansHeld = [.. _plansHeld, planId];
        }

        PlanId = planId;
        PriceId = price?.Id;
        PendingPriceId = null;
        PendingQuantity = null;
        Quantity = price?.FitQuantity(quantity ?? Quantity);
        EntitlementVersion++;
        if (previousPlanId != planId || previousPriceId != PriceId)
        {
            RaiseDomainEvent(new SubscriptionPlanChanged(Id, SubscriberId, previousPlanId, planId, previousPriceId, PriceId));
        }

        if (!eligible || price is not { HasIntro: true })
        {
            return false;
        }

        Grant(price);
        return true;
    }

    /// <summary>
    /// Schedules the move to <paramref name="priceId"/> at the next renewal, replacing any earlier one; a trial changes
    /// at once, and one ending at period end has no renewal.
    /// </summary>
    public SubscriptionError? ScheduleChange(Guid priceId, int? quantity = null)
    {
        if (priceId == Guid.Empty || priceId == PriceId)
        {
            return SubscriptionError.Validation("A scheduled change needs a price other than the current one.", nameof(PendingPriceId));
        }

        if (RequireRenewal() is { } refused)
        {
            return refused;
        }

        PendingPriceId = priceId;
        PendingQuantity = quantity;
        return null;
    }

    /// <summary>Sets the units held now (more units, or any change during a trial), withdrawing fewer units scheduled for the renewal.</summary>
    public SubscriptionError? ChangeQuantity(int? quantity)
    {
        if (quantity is < 1)
        {
            return SubscriptionError.Validation("A subscription holds at least one unit.", nameof(Quantity));
        }

        Quantity = quantity;
        PendingQuantity = null;
        EntitlementVersion++;
        return null;
    }

    /// <summary>Schedules fewer units for the next renewal, which keeps the units paid for until then.</summary>
    public SubscriptionError? ScheduleQuantity(int quantity)
    {
        if (quantity < 1 || quantity == Quantity)
        {
            return SubscriptionError.Validation("A scheduled quantity is at least one unit, other than the current one.", nameof(PendingQuantity));
        }

        if (RequireRenewal() is { } refused)
        {
            return refused;
        }

        PendingQuantity = quantity;
        return null;
    }

    /// <summary>Moves to the units scheduled for the renewal, if any; true when it did.</summary>
    public bool ApplyPendingQuantity()
    {
        if (PendingQuantity is not { } next)
        {
            return false;
        }

        Quantity = next;
        PendingQuantity = null;
        EntitlementVersion++;
        return true;
    }

    /// <summary>
    /// The eligibility rule for an introductory price: once per subscriber per plan, so a plan the subscription was ever
    /// on (a trial, a canceled or lapsed period included) is not eligible.
    /// </summary>
    public bool IsIntroEligible(Guid planId) => !_plansHeld.Contains(planId);

    /// <summary>
    /// Grants a new subscription <paramref name="price"/>'s introductory terms on its first plan. Refused for a price of
    /// another plan or without terms, and once the subscription was granted terms or held another plan.
    /// </summary>
    public SubscriptionError? GrantIntro(Price price)
    {
        ArgumentNullException.ThrowIfNull(price);
        if (!price.HasIntro || price.PlanId != PlanId)
        {
            return SubscriptionError.Validation($"Price {price.Id} has no introductory terms for the current plan.");
        }

        if (IntroPriceId is not null || _plansHeld.Count != 1)
        {
            return SubscriptionError.Conflict($"Subscription {Id} is not eligible for an introductory price on plan {PlanId}.");
        }

        Grant(price);
        return null;
    }

    /// <summary>
    /// True when a period billed at <paramref name="price"/> takes the introductory amount: periods are left, and the
    /// price is the one granted or one that replaced it (same plan, interval and currency, after a repricing).
    /// </summary>
    public bool IntroAppliesTo(Price price)
    {
        ArgumentNullException.ThrowIfNull(price);
        if (!HasIntroLeft)
        {
            return false;
        }

        return IntroPriceId == price.Id
            || (price.PlanId == PlanId
                && IntroInterval == price.Interval
                && string.Equals(IntroCurrency, price.Currency, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// What a period billed at <paramref name="price"/> for <paramref name="quantity"/> units costs with the introductory
    /// amount in place of the price's base amount; units beyond the included ones bill in full.
    /// </summary>
    public decimal IntroAmountFor(Price price, int? quantity)
    {
        ArgumentNullException.ThrowIfNull(price);
        return price.AmountFor(quantity) - price.Amount + Math.Min(IntroAmount ?? price.Amount, price.Amount);
    }

    /// <summary>Counts a billed period at the introductory amount; the period number, or null when none is left.</summary>
    public int? UseIntroPeriod()
    {
        if (!HasIntroLeft)
        {
            return null;
        }

        IntroPeriodsUsed++;
        return IntroPeriodsUsed;
    }

    /// <summary>Ends the introductory price early: the plan was left, the subscription locked, or a period billed on other terms.</summary>
    public void ForfeitIntro()
    {
        if (HasIntroLeft)
        {
            IntroPeriods = IntroPeriodsUsed;
        }
    }

    /// <summary>Withdraws the scheduled change, so the subscription renews on its current price and units.</summary>
    public SubscriptionError? ClearPendingChange()
    {
        if (PendingPriceId is null && PendingQuantity is null)
        {
            return SubscriptionError.Conflict($"Subscription {Id} has no scheduled change.");
        }

        PendingPriceId = null;
        PendingQuantity = null;
        return null;
    }

    /// <summary>
    /// The longest provider customer or subscription id accepted: room for an app store's purchase token. Google Play
    /// documents no limit; its tokens have run past 1,000 characters, and one with the app's package name in front past
    /// 1,050.
    /// </summary>
    public const int MaxProviderIdLength = 1100;

    /// <summary>
    /// Hands the subscription to a payment provider that bills it from now on, under the provider's own customer and
    /// subscription ids (a new provider subscription replaces an ended one); the last report's instant starts over.
    /// </summary>
    public SubscriptionError? BindProvider(string provider, string customerId, string subscriptionId)
    {
        if (customerId?.Length > MaxProviderIdLength || subscriptionId?.Length > MaxProviderIdLength)
        {
            return SubscriptionError.Validation($"A provider's customer and subscription ids are at most {MaxProviderIdLength} characters.");
        }

        if (!PaymentProviders.IsValidName(provider)
            || provider == PaymentProviders.Manual
            || string.IsNullOrWhiteSpace(customerId)
            || string.IsNullOrWhiteSpace(subscriptionId))
        {
            return SubscriptionError.Validation("A provider binding needs an online provider and its customer and subscription ids.");
        }

        if (Provider != provider || ProviderSubscriptionId != subscriptionId)
        {
            ProviderModifiedAt = null;
        }

        Provider = provider;
        ProviderCustomerId = customerId;
        ProviderSubscriptionId = subscriptionId;
        return null;
    }

    /// <summary>
    /// Takes the subscription back to manual billing: refused while an online provider still holds a live subscription
    /// for it (change it there).
    /// </summary>
    public SubscriptionError? BillManually()
    {
        if (Provider != PaymentProviders.Manual
            && ProviderSubscriptionId is not null
            && State is not (SubscriptionState.Incomplete or SubscriptionState.Locked))
        {
            return SubscriptionError.Conflict($"Subscription {Id} is billed by {Provider}; change it there.");
        }

        Provider = PaymentProviders.Manual;
        ProviderSubscriptionId = null;
        ProviderModifiedAt = null;
        return null;
    }

    /// <summary>True when a provider report modified at <paramref name="modifiedAt"/> is newer than the last one applied.</summary>
    public bool IsNewerProviderReport(DateTime modifiedAt) =>
        ProviderModifiedAt is not { } applied || AsStored(modifiedAt) > AsStored(applied);

    /// <summary>True when a provider report modified at <paramref name="modifiedAt"/> is the last one applied, read again.</summary>
    public bool IsSameProviderReport(DateTime modifiedAt) => ProviderModifiedAt is { } applied && AsStored(modifiedAt) == AsStored(applied);

    /// <summary>Remembers the instant of the provider report just applied, so an older or replayed one changes nothing.</summary>
    public void RecordProviderReport(DateTime modifiedAt)
    {
        if (IsNewerProviderReport(modifiedAt))
        {
            ProviderModifiedAt = modifiedAt;
        }
    }

    // The instant at microsecond precision, as most database timestamp columns keep it, so a report read back from the
    // database compares equal to the one first applied.
    private static DateTime AsStored(DateTime instant) => new(instant.Ticks - (instant.Ticks % 10), instant.Kind);

    private static SubscriptionError? RequireOrdered(DateTime start, DateTime end) =>
        end > start ? null : SubscriptionError.Validation($"A subscription period must end after it starts ({start:O} to {end:O}).");

    // AddMonths and AddYears clamp to a short month's last day, as the billing day does.
    private static bool IsOneInterval(DateTime start, DateTime end) => start.AddMonths(1) == end || start.AddYears(1) == end;

    // True when the end is a whole number of months after the anchor, clamped the same way.
    private static bool IsOnGrid(DateTime anchor, DateTime end)
    {
        var months = ((end.Year - anchor.Year) * 12) + end.Month - anchor.Month;
        return months > 0 && anchor.AddMonths(months) == end;
    }

    private SubscriptionError? Move(SubscriptionState[] allowedFrom, SubscriptionState to, ProviderStatus providerStatus)
    {
        if (Array.IndexOf(allowedFrom, State) < 0)
        {
            return Refused(to);
        }

        State = to;
        ProviderStatus = providerStatus;
        AccessState = AccessFor(to);
        GraceEndsAt = null;
        EntitlementVersion++;
        return null;
    }

    // A scheduled change needs a renewal to take effect at: not a trial, nor a subscription ending at its period end.
    private SubscriptionError? RequireRenewal() =>
        Array.IndexOf(SchedulableFrom, State) < 0 || CancelAtPeriodEnd
            ? SubscriptionError.Conflict($"Subscription {Id} has no renewal to schedule a change for while {State}.")
            : null;

    // The cancellation flag is an edge of Active alone, so its absent edges report Active to Active.
    private SubscriptionError? RequireActive(bool cancelling) =>
        State == SubscriptionState.Active && CancelAtPeriodEnd == cancelling ? null : Refused(SubscriptionState.Active);

    // The subscriber's reason and note; a note alone counts as Other.
    private void RecordCancellation(DateTime requestedAt, CancellationReason? reason, string? text)
    {
        CancellationReason = reason ?? (text is null ? null : SharedKernel.Enums.CancellationReason.Other);
        CancellationNote = text;
        CancelRequestedAt = requestedAt;
    }

    private SubscriptionError Refused(SubscriptionState to) => SubscriptionError.Conflict($"Subscription {Id} cannot move from {State} to {to}.");

    private void StartCycle(DateTime periodStart, DateTime periodEnd, bool restart)
    {
        CycleId++;
        BillingAnchor = AnchorFor(periodStart, periodEnd, restart);
        SetPeriod(periodStart, periodEnd);
    }

    // A restart one interval long anchors on its start; any other period keeps an anchor whose grid holds its end (a
    // renewal, or an invoice paid late), else anchors on its start when one interval long, or on its end.
    private DateTime AnchorFor(DateTime periodStart, DateTime periodEnd, bool restart)
    {
        var oneInterval = IsOneInterval(periodStart, periodEnd);
        if (restart && oneInterval)
        {
            return periodStart;
        }

        if (BillingAnchor is { } anchor && IsOnGrid(anchor, periodEnd))
        {
            return anchor;
        }

        return oneInterval ? periodStart : periodEnd;
    }

    private void Grant(Price price)
    {
        IntroPriceId = price.Id;
        IntroAmount = price.IntroAmount;
        IntroPeriods = price.IntroPeriods!.Value;
        IntroPeriodsUsed = 0;
        IntroInterval = price.Interval;
        IntroCurrency = price.Currency;
    }

    private void SetPeriod(DateTime periodStart, DateTime periodEnd)
    {
        PeriodStart = periodStart;
        PeriodEnd = periodEnd;
        RenewalAt = periodEnd;
    }
}
