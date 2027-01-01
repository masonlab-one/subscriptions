# Plan: end a subscription at the provider

Approved on 1 January 2027.

An app will be able to end a live subscription at the payment provider straight away, for example before it deletes an
account. Polar is the first provider to support it.

| Package | Change |
| --- | --- |
| `MasonLab.Subscriptions` | A new provider role with two methods, one small result type, one new error code, and the provider's HTTP status on errors |
| `MasonLab.Subscriptions.Polar` | Polar takes that role |

Nothing that compiles today breaks: no existing interface, method or result type is removed or changes shape.

## The problem

`Subscription.End()` ends only the app's own record. The docs already say that the provider's subscription must be
ended too, but no package offers a way to do it. An app that deletes the account anyway leaves a subscription that
keeps charging.

## What already exists

| Existing | Why it isn't enough |
| --- | --- |
| `IPaymentSubscriptionControl.SetCancelAtPeriodEndAsync` | Cancels only at the end of the paid period. Until then the customer can switch it back on in Polar's portal, and then it renews. |
| `Subscription.End()` | Local record only. |
| Calling Polar's API from the app | Every app would repeat the error handling below. |

The closest match is `IPaymentSubscriptionControl`. Extending it would break every provider written outside this
repository, and it would force a provider that can only end subscriptions to offer a portal as well. So this is a
separate role.

## Public API

```csharp
/// A provider that can end a running subscription for good.
public interface IPaymentSubscriptionEnding : IPaymentProvider
{
    Task<Result<bool>> CanEndAsync(
        string providerSubscriptionId, CancellationToken cancellationToken = default);

    Task<Result<ProviderSubscriptionEnd>> EndAsync(
        string providerSubscriptionId, CancellationToken cancellationToken = default);
}

public sealed record ProviderSubscriptionEnd(DateTime AccessEndsAt); // UTC

// Additions to existing types
SubscriptionErrorCodes.NotSupported
SubscriptionError.NotSupported(string message)
SubscriptionError.ProviderStatusCode // int?, the provider's HTTP status
```

Neither method has a default body, so an implementation that doesn't match fails to compile.

### What success promises

- No further renewal is charged, and a failed payment is not retried. Usage so far may still be billed.
- The customer can't switch the subscription back on.
- Nothing is refunded.
- `AccessEndsAt` is when the provider ends access: now, or the end of the paid period.

Two limits of that promise, which the method's documentation states:

- **Usage-based prices:** Polar bills the usage so far when it ends an *active* subscription, so one last charge can
  follow success. Fixed and per-seat prices aren't affected. Polar's
  [public code](https://github.com/polarsource/polar/blob/756636d96b0718c6dcce8704c0d60d9d92a0d91e/server/polar/subscription/service.py)
  does this on purpose.
- **A payment already being processed** at that moment can still go through. The subscription stays ended.

### Every answer

| Situation | Answer |
| --- | --- |
| Ended by this call | Success, ending now |
| Already ended or expired | Success, with the date it ended |
| Set to cancel at the period's end | Ended now. That state alone is never a success |
| Payment being retried (`past_due`), trialing or paused | Ended now |
| Unknown id | `NotFound` |
| Token missing, wrong or without the scope | `ProviderSetup`, with the status |
| Refused while still running | `Conflict`, with the status |
| Timeout, 429 or 5xx | `ProviderUnavailable` |
| A subscription this provider can't end | `CanEndAsync` gives false, `EndAsync` gives `NotSupported` |

## How Polar behaves

Read from Polar's docs and its public server code of 31 December 2026, and confirmed in Polar's sandbox on 1 January
2027, except the billing of usage-based prices, which the sandbox check did not cover.

| Question | Finding | Confidence |
| --- | --- | --- |
| Does revoke work when a cancel at the period's end is set? | Yes. The code allows it, and [Polar's own tests](https://github.com/polarsource/polar/blob/756636d96b0718c6dcce8704c0d60d9d92a0d91e/server/tests/subscription/test_service.py) cover it. | Certain |
| Does it work in `past_due`? | Yes. Polar voids the unpaid orders in the background, and the retry job skips ended subscriptions. Retries otherwise run [up to day 21](https://polar.sh/docs/features/subscriptions/failed-payments). | Certain |
| Can the customer undo it? | No. Polar's docs say that [revoking can't be undone](https://polar.sh/docs/features/subscriptions/manage). | Certain |
| Which scope is needed? | Only `subscriptions:write`. Polar accepts that scope for reading the subscription too. | Certain |
| Does 403 mean "already ended"? | Not by itself. A missing scope and an ended subscription both give 403, so the code reads the subscription again. | Certain |

### No "undo the cancel, then revoke" step

One idea was to withdraw a period-end cancel, revoke, and restore the cancel if the revoke fails. This plan leaves that
out, even as a fallback:

- If the process dies after the first step, a customer who had cancelled is renewed and charged.
- Withdrawing also erases the customer's cancellation reason, and Polar reports the subscription as running again.
- According to Polar's code, it isn't needed.

The sandbox did not refuse. If Polar ever does, `EndAsync` leaves the period-end cancel in place and returns `Conflict`.

### Other choices in the Polar code

- `CanEndAsync` returns true without calling Polar, because Polar can end every subscription it sells. It doesn't check
  that the id exists.
- A call that times out may still have worked. Calling again is safe: the second call finds the subscription ended and
  succeeds.
- After success, Polar still sends its webhooks. If the app has already deleted its record, Hosting lists them as
  `Unmatched`.

## Tests

**Automated, with a fake Polar:** the answers Polar can give, plus these:

- The request is a PATCH with `{"revoke": true}`, and only the subscription address is called.
- A 403 followed by an ended subscription is a success, and one followed by a running subscription is not.
- A 403 followed by a failed read is `ProviderUnavailable`.
- A repeated call gives the same end date.
- The period-end cancel is never withdrawn.

**In Polar's sandbox, by hand, passed on 1 January 2027:**

1. End an active subscription, then end it again.
2. End one that is set to cancel at the period's end.
3. End one in `past_due`, and confirm that its order is voided. Polar charges a renewal 15 minutes after the period ends,
   so a payment that will fail shows only then.
4. Run all of it with a token that has only `subscriptions:write`, then repeat the calls on the ended subscriptions with
   a token that can only read.

## Decisions

1. **A separate role**, not an extension of `IPaymentSubscriptionControl`, for the reasons under "What already exists".
2. **`DateTime` in UTC** for the end date, because every other date in the package uses it.
3. **Stripe comes later**, as its own change with its own tests. Stripe
   [has such a call](https://docs.stripe.com/api/subscriptions/cancel); until then, an app on Stripe finds that the role
   is missing.
