using MasonLab.SharedKernel.Entities.Models;
namespace MasonLab.Subscriptions.Domain.Entities;

/// <summary>
/// A plan subscribers choose: its trial, grace and money-back days. Its prices (<see cref="Price"/>) say what it costs;
/// what it entitles is resolved by <c>EntitlementResolver</c>.
/// </summary>
public sealed class Plan : AggregateEntity
{
    /// <summary>The longest plan name accepted.</summary>
    public const int MaxNameLength = 200;

    private string _name = string.Empty;
    private int _trialDays;
    private int _graceDays;
    private int _moneyBackDays;

    // For a persistence mapper (EF Core): every property is set from storage.
    private Plan()
    {
    }

    /// <summary>A plan named <paramref name="name"/>, with no trial, grace or money-back days.</summary>
    /// <exception cref="ArgumentException">The name is empty or longer than <see cref="MaxNameLength"/>.</exception>
    public Plan(string name, Guid? id = null)
    {
        if (id is { } given)
        {
            Id = given;
        }

        Name = name;
    }

    /// <summary>The name subscribers see.</summary>
    /// <exception cref="ArgumentException">The name is empty or longer than <see cref="MaxNameLength"/>.</exception>
    public string Name
    {
        get => _name;
        set
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            if (value.Trim().Length > MaxNameLength)
            {
                throw new ArgumentException($"A plan name is at most {MaxNameLength} characters.", nameof(value));
            }

            _name = value.Trim();
        }
    }

    /// <summary>The trial a new subscription starts with; 0 for none.</summary>
    public int TrialDays
    {
        get => _trialDays;
        set => _trialDays = NotNegative(value);
    }

    /// <summary>How long access stays full after a trial ends unpaid or the payment retries run out; 0 locks at once.</summary>
    public int GraceDays
    {
        get => _graceDays;
        set => _graceDays = NotNegative(value);
    }

    /// <summary>How long after a payment the subscriber may ask for its money back; 0 for none.</summary>
    public int MoneyBackDays
    {
        get => _moneyBackDays;
        set => _moneyBackDays = NotNegative(value);
    }

    /// <summary>Where the plan is shown among the others: lower first (see <c>PricingOrder</c>). Default 0.</summary>
    public int Position { get; set; }

    /// <summary>True once retired: subscribers on it keep it, new ones cannot choose it.</summary>
    public bool IsRetired { get; private set; }

    /// <summary>Retires the plan.</summary>
    public void Retire() => IsRetired = true;

    private static int NotNegative(int days)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(days);
        return days;
    }
}
