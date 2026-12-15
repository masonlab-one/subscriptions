namespace MasonLab.Subscriptions.SharedKernel.Results;

/// <summary>A value, or the <see cref="SubscriptionError"/> that refused it. Create one with <see cref="Result"/>.</summary>
/// <typeparam name="T">The value's type.</typeparam>
public readonly record struct Result<T>
{
    internal Result(T? value, SubscriptionError? error)
    {
        Value = value;
        Error = error;
    }

    /// <summary>The value; default when <see cref="Error"/> is set.</summary>
    public T? Value { get; }

    /// <summary>Why the value was refused; null on success.</summary>
    public SubscriptionError? Error { get; }

    /// <summary>True when there is a value.</summary>
    public bool IsSuccess => Error is null;
}

/// <summary>Creates <see cref="Result{T}"/> values.</summary>
public static class Result
{
    /// <summary>A success holding <paramref name="value"/>.</summary>
    public static Result<T> Success<T>(T value) => new(value, null);

    /// <summary>A failure carrying <paramref name="error"/>.</summary>
    public static Result<T> Failure<T>(SubscriptionError error) => new(default, error ?? throw new ArgumentNullException(nameof(error)));
}
