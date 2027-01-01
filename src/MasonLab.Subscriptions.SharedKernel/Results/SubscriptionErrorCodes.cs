namespace MasonLab.Subscriptions.SharedKernel.Results;

/// <summary>The codes a <see cref="SubscriptionError"/> carries.</summary>
public static class SubscriptionErrorCodes
{
    /// <summary>The input is not acceptable (HTTP 400 or 422).</summary>
    public const string Validation = nameof(Validation);

    /// <summary>The current state does not allow the operation (HTTP 409).</summary>
    public const string Conflict = nameof(Conflict);

    /// <summary>The thing named does not exist (HTTP 404).</summary>
    public const string NotFound = nameof(NotFound);

    /// <summary>A signature or credential did not verify (HTTP 401).</summary>
    public const string Unauthorized = nameof(Unauthorized);

    /// <summary>The payment provider could not be reached or failed; a retry may succeed (HTTP 503).</summary>
    public const string ProviderUnavailable = nameof(ProviderUnavailable);

    /// <summary>The provider refused this application's credentials or setup; a person must fix it (HTTP 503, alert operators).</summary>
    public const string ProviderSetup = nameof(ProviderSetup);

    /// <summary>The provider has no way to do this for the thing named; neither a retry nor a setup change helps (HTTP 409).</summary>
    public const string NotSupported = nameof(NotSupported);
}
