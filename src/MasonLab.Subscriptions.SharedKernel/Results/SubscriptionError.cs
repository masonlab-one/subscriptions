namespace MasonLab.Subscriptions.SharedKernel.Results;

/// <summary>
/// Why an operation was refused: a <see cref="Code"/> from <see cref="SubscriptionErrorCodes"/>, a message a person can
/// read, and per-field errors for a validation failure. Operations return it instead of throwing, so a refused transition
/// leaves the object unchanged and the caller decides how to answer.
/// </summary>
/// <param name="Code">A <see cref="SubscriptionErrorCodes"/> value.</param>
/// <param name="Message">What was refused, in plain words.</param>
/// <param name="FieldErrors">The fields at fault, for a validation failure; null otherwise.</param>
public sealed record SubscriptionError(string Code, string Message, IReadOnlyDictionary<string, string[]>? FieldErrors = null)
{
    /// <summary>
    /// For <see cref="SubscriptionErrorCodes.ProviderUnavailable"/>: when the provider asked to be called again (its
    /// <c>Retry-After</c>), so work that can wait holds off until then; null when it named no time.
    /// </summary>
    public DateTime? RetryAt { get; init; }

    /// <summary>The HTTP status the payment provider refused with, or null when it gave none or its connector does not say.</summary>
    public int? ProviderStatusCode { get; init; }

    /// <summary>A refused input.</summary>
    public static SubscriptionError Validation(string message, string? field = null) =>
        new(SubscriptionErrorCodes.Validation, message, field is null ? null : new Dictionary<string, string[]> { [field] = [message] });

    /// <summary>A refused transition: the object is not in a state that allows it.</summary>
    public static SubscriptionError Conflict(string message) => new(SubscriptionErrorCodes.Conflict, message);

    /// <summary>The thing named does not exist.</summary>
    public static SubscriptionError NotFound(string message) => new(SubscriptionErrorCodes.NotFound, message);

    /// <summary>A delivery or request failed its signature or credentials.</summary>
    public static SubscriptionError Unauthorized(string message) => new(SubscriptionErrorCodes.Unauthorized, message);

    /// <summary>The payment provider could not be reached or failed; a retry may succeed.</summary>
    public static SubscriptionError ProviderUnavailable(string message) => new(SubscriptionErrorCodes.ProviderUnavailable, message);

    /// <summary>
    /// The payment provider refused this application's credentials or setup (a revoked token, a missing scope, no
    /// webhook secret): a person must fix the configuration, so a retry does not help.
    /// </summary>
    public static SubscriptionError ProviderSetup(string message) => new(SubscriptionErrorCodes.ProviderSetup, message);

    /// <summary>The payment provider has no way to do this for the thing named, so neither a retry nor a setup change helps.</summary>
    public static SubscriptionError NotSupported(string message) => new(SubscriptionErrorCodes.NotSupported, message);
}
