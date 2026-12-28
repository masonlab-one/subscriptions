# MasonLab.Subscriptions documentation

New here? Start with [Getting started](getting-started.md): it builds billing into one app from install to a paying
subscriber, step by step, and links to the page behind each step. Every page ends with links to the previous and next
page, so you can also read them in order.

The engine is pure: it never does I/O. Your app loads and saves the entities, calls the providers, and runs the
background jobs; the engine decides what each step means. The Hosting package runs those background jobs for you on
the EF Core tables, from your own queue or its built-in worker.

## Reading order

| Step | Page | What it covers |
| --- | --- | --- |
| 1 | [Getting started](getting-started.md) | The whole path from install to a paying subscriber |
| 2 | [Concepts](flows/concepts.md) | Packages, entities, results instead of exceptions, time, money |
| 3 | [Subscription lifecycle](flows/lifecycle.md) | The state machine and what each state grants |
| 4 | [EF Core storage](flows/ef-core.md) | Mapping, concurrency, sweep claims, webhook inbox, five databases |
| 5 | [Base entity types](flows/shared-kernel.md) | Ids, audit columns, soft delete, domain events |
| 6 | [Polar](flows/polar.md) | Options, dashboard setup, events, errors |
| 7 | [Stripe](flows/stripe.md) | Options, dashboard setup, events, plan changes, refunds, errors |
| 8 | [Plans and prices](flows/plans-and-prices.md) | Pricing models, seats and bands, quotes, intro offers, invoice lines |
| 9 | [Checkout and first payment](flows/checkout.md) | A subscriber buys a plan |
| 10 | [Trials](flows/trials.md) | Free time before the first payment |
| 11 | [Webhooks and provider sync](flows/webhooks.md) | Provider events: verify, store once, apply, reconcile |
| 12 | [Entitlements](flows/entitlements.md) | What a subscriber may use, and caching it |
| 13 | [Renewals and the sweep](flows/renewals-and-sweep.md) | The background job: renewals, reminders, overdue, grace, locks |
| 14 | [Running it in the background](flows/hosting.md) | The Hosting package: webhook processing with retries and replay, sweep and reconcile runners, your own queue or the built-in worker |
| 15 | [Plan changes](flows/plan-changes.md) | Upgrades, downgrades and seats |
| 16 | [Cancellation](flows/cancellation.md) | Cancel, undo, end now, contracts |
| 17 | [Manual billing](flows/manual-billing.md) | Bank transfer, cash and cheque customers |
| 18 | [Refunds and disputes](flows/refunds-and-disputes.md) | Money back and chargebacks |
| 19 | [Writing a payment provider](flows/providers.md) | Adding a provider other than Manual, Polar and Stripe |
| 20 | [Dashboard](flows/dashboard.md) | The read-only dashboard in your app, and adding pages to it from another package |
| 21 | [Troubleshooting](troubleshooting.md) | Common errors, their causes and fixes |

## By package

| Package | Pages |
| --- | --- |
| `MasonLab.Subscriptions` | Concepts, lifecycle, plans and prices, trials, checkout, sweep, plan changes, cancellation, manual billing, refunds, entitlements, providers |
| `MasonLab.Subscriptions.EntityFrameworkCore` | EF Core storage, base entity types, and the inbox and claims parts of webhooks and the sweep |
| `MasonLab.Subscriptions.Polar` | Polar, webhooks, checkout, refunds and disputes |
| `MasonLab.Subscriptions.Stripe` | Stripe, webhooks, checkout, plan changes, refunds and disputes |
| `MasonLab.Subscriptions.Hosting` | Running it in the background, and the hosted parts of webhooks, the sweep and disputes |
| `MasonLab.Subscriptions.Dashboard` | Dashboard |

Diagrams are drawn with [Mermaid](https://mermaid.js.org/).
