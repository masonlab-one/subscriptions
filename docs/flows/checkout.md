# Checkout and first payment

_Step 9 of 20 in the [reading order](../README.md#reading-order)._

A subscriber picks a plan and a price. You create an `Incomplete` subscription, send the subscriber to pay, and the
payment activates it. Who collects the money decides how the payment arrives: an online provider reports it by webhook,
and with manual billing an operator records it.

```mermaid
sequenceDiagram
    actor S as Subscriber
    participant App as Your app
    participant Engine as Engine
    participant P as Provider (e.g. Polar)
    S->>App: Choose plan and price
    App->>Engine: new Subscription(subscriberId, planId, priceId)
    App->>App: Save (Incomplete)
    App->>P: CreateCheckoutAsync(request)
    P-->>App: PaymentCheckout(Url)
    App-->>S: Redirect to Url
    S->>P: Pay
    P-->>App: Webhook (subscription, order.paid)
    App->>Engine: BindProvider, ProviderStateSync.Apply / SubscriptionLifecycle.Pay
    App->>App: Save (Active)
```

## 1. Create the subscription

```csharp
var subscription = new Subscription(subscriberId, plan.Id, price.Id);

// An intro offer for a first-time subscriber to this plan:
if (price.HasIntro)
{
    subscription.GrantIntro(price);
}

// A plan with a trial starts trialing instead (see Trials):
if (plan.TrialDays > 0)
{
    subscription.StartTrial(now, now.AddDays(plan.TrialDays));
}
```

Check the plan is not retired (`plan.IsRetired`) and the price not archived (`price.IsArchived`) before you sell them.
`GrantIntro` is refused for a subscription that already had an intro price or has held another plan.

## 2. Pick the checkout

`PaymentProviderRegistry.ResolveCheckout(subscription)` returns the provider that bills this subscription, or the single
online checkout you registered. With none registered it returns a `Conflict`: the subscription is billed by hand.

```csharp
var registry = new PaymentProviderRegistry(serviceProvider.GetServices<IPaymentProvider>());
var checkout = registry.ResolveCheckout(subscription);
if (!checkout.IsSuccess)
{
    // Manual billing: issue the first invoice instead (step 3b).
}
```

A provider's `CreateCheckoutAsync` returns a `PaymentCheckout`. When its `SettledByHand` is true (`Url` is null, as
`PaymentCheckout.ByHand` is for Manual) there is no page to send the subscriber to: issue an invoice and record the
payment by hand (step 3b).

## 3a. Online provider

```csharp
var request = new PaymentCheckoutRequest(
    SubscriberId: subscriberId,
    SubscriptionId: subscription.Id,
    PriceId: price.Id,
    ProviderPriceId: price.ProviderPriceIds[checkout.Value!.Name],
    Currency: price.Currency,
    CustomerName: customerName,
    CustomerEmail: customerEmail,
    ReturnUrl: new Uri("https://app.example.com/billing/done"))
{
    // Intro price at the provider, if you linked one:
    ProviderDiscountId = price.IntroProviderDiscountIds.GetValueOrDefault(checkout.Value!.Name),

    // Seats on a per-unit price (Polar sells these as seat-based products):
    Quantity = price.FitQuantity(seats),

    // Lets a provider that supports it (Stripe) run a repeated call once:
    IdempotencyKey = $"checkout-{subscription.Id}",
};

var session = await checkout.Value!.CreateCheckoutAsync(request, cancellationToken);
return session.IsSuccess ? Results.Redirect(session.Value!.Url!.ToString()) : Problem(session.Error!);
```

Link each price to the provider's price once with `price.SetProviderPriceIds(...)`. Check the link first with
`GetProductAsync(providerPriceId)`: it returns the product as the provider sells it now (name, interval, amounts per
currency, archived or not), or `NotFound`.

Nothing changes on your side until the provider reports the payment. The provider's events bind the subscription
(`BindProvider(provider.Name, customerId, subscriptionId)`) and activate it; see
[Webhooks and provider sync](webhooks.md).

A failed or abandoned checkout leaves the subscription `Incomplete`. Cancel it (`Cancel` ends an Incomplete one at
once) or let the subscriber try again.

## 3b. Manual billing

```csharp
var invoice = ManualBilling.InvoiceFirstPeriod(subscription, plan, price, issuedAt: now, dueDays: 7).Value!;
invoice.AssignNumber(InvoiceNumber.Format(InvoiceNumber.DefaultPrefix, nextSequence));
```

When the transfer arrives, `ManualBilling.RecordPayment` marks the invoice paid and activates the subscription for the
invoiced period. See [Manual billing](manual-billing.md).

## What "paid" does

Both paths end in `SubscriptionLifecycle.Pay(subscription, paidAt, periodEnd)`:

| Before | After |
| --- | --- |
| Incomplete, Trialing, Grace | `Activate`: Active, a new cycle from the payment |
| Locked | `Unlock`: Active, a new cycle, no pending cancellation |
| PastDue | `Recover`, then `Renew` if the paid period is later |
| Active | `Renew` if the paid period ends later; otherwise nothing (a replayed payment) |

## One-off purchases

`Price.CreateOneOff` makes a price that is charged once and never bills a subscription. Sell it with
`CreateOneOffCheckoutAsync(new OneOffCheckoutRequest(...))`, which carries a `PurchaseId` of yours. The provider reports
it as `OneOffOrderPaid` with that id.

---

<!-- nav -->

- Previous: [Plans and prices](plans-and-prices.md)
- [Documentation home](../README.md)
- Next: [Trials](trials.md)
