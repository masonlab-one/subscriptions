# Dashboard

_Step 20 of 21 in the [reading order](../README.md#reading-order)._

`MasonLab.Subscriptions.Dashboard` serves a read-only dashboard from your own ASP.NET Core app: subscribers and their
states, upcoming renewals, invoices, payments, providers and webhooks. The pages are built into the package, so your
app needs no Node or front-end build. The dashboard only reads; it changes nothing. Other packages can add pages of
their own, and they show in the same menu.

## Setup

```csharp
builder.Services.AddSubscriptionsDashboard()
    .ReadFrom<BillingDbContext>();

var app = builder.Build();
app.MapSubscriptionsDashboard("/subscriptions")
   .RequireAuthorization("SubscriptionsStaff");
```

The dashboard is then at `/subscriptions/`. It follows the app's path base, so behind `/app` it is at
`/app/subscriptions/`.

`ReadFrom<TContext>()` names the `DbContext` that holds the subscription tables (the one that calls
`ApplySubscriptionModel`). The dashboard creates its contexts through `IDbContextFactory<TContext>`, so register one:

```csharp
builder.Services.AddDbContextFactory<BillingDbContext>(o => o.UseNpgsql(connectionString).UseSubscriptions());
```

It reads every subscriber: the subscriber filter (`SubscriptionModelOptions.SubscriberFilter`) is ignored for the
dashboard's queries, and nothing is tracked. Without `ReadFrom`, the shell and added pages still work, and the read
endpoints answer 404.

## The pages

| Page | What it shows |
| --- | --- |
| Overview | Subscribers by state, trials ending in 7 days, renewals in the next 14 days, webhooks of the last 7 days, and what needs attention: paused providers, failed and unmatched webhooks, disputed payments |
| Subscribers | Every subscription with its state, plan, provider, period end, what happens then, and price; filters by state and provider; search by id or name |
| One subscriber | Plan, price, access, units, the current period, contract end, the provider's ids, invoices and payments |
| Invoices | Open, overdue (open past its due date), paid and void invoices |
| Payments | Received, disputed and lost payments, with the tax a customer withheld |
| Providers | Each installed provider: answering or paused, its subscriptions, last webhook, webhooks to check, and what it can do |
| Webhooks | Events to check first (failed and unmatched), then all; one event with its body |

Lists show 25 rows a page. The tab, provider, search and page are in the address, so a link shows the same rows. Times
show in UTC. Each reader picks Auto, Light or Dark; Auto follows the system setting. The menu can shrink to its
icons, each named in a tooltip, and the browser remembers that choice; on a phone it opens from the menu button.

The Providers page lists the providers in `PaymentProviderRegistry`, and shows a provider as paused while
`ProviderHealth` (from `MasonLab.Subscriptions.Hosting`) reports it unavailable. Without either, it lists none.

### Subscriber names

The tables store only your subscriber ids. To show names, and to search by them, register an `ISubscriberNames`:

```csharp
public sealed class OrganizationNames(AppDbContext db) : ISubscriberNames
{
    public async Task<IReadOnlyDictionary<string, string>> NamesAsync(
        IReadOnlyCollection<string> subscriberIds, CancellationToken cancellationToken = default) =>
        await db.Organizations.Where(o => subscriberIds.Contains(o.Id))
            .ToDictionaryAsync(o => o.Id, o => o.Name, cancellationToken);

    public async Task<IReadOnlyCollection<string>> SearchAsync(
        string text, int limit, CancellationToken cancellationToken = default) =>
        await db.Organizations.Where(o => o.Name.Contains(text)).Select(o => o.Id).Take(limit)
            .ToListAsync(cancellationToken);
}

builder.Services.AddScoped<ISubscriberNames, OrganizationNames>();
```

`NamesAsync` gets the ids of one page of rows at a time; an id it leaves out shows as the id alone. `SearchAsync` is
optional: without it, search matches ids only.

## Who can open it

The dashboard shows billing data for every subscriber, so give it a policy that only your staff meet:

```csharp
builder.Services.AddAuthorization(o => o.AddPolicy("SubscriptionsStaff", p => p
    .RequireAuthenticatedUser()
    .RequireRole("billing-staff")));

app.MapSubscriptionsDashboard("/subscriptions")
   .RequireAuthorization("SubscriptionsStaff");
```

`RequireAuthorization()` with no policy or role only asks for a signed-in user, so every customer of your app could
read it (unless you made the app's default policy stricter). When the app starts with the dashboard set up that way,
the log gets a warning.

`MapSubscriptionsDashboard` returns the dashboard's `RouteGroupBuilder`, so any endpoint convention works on it: a
policy, rate limiting, CORS, or a host filter.

Until the endpoints require authorization, the dashboard answers only requests straight from the same machine in the
Development environment, and nobody in any other environment: every address answers 404, and the log gets a warning
that says why. `SubscriptionsDashboardOptions.Access` changes that:

| `Access` | Who gets an answer |
| --- | --- |
| `Default` | Anyone your authorization lets through, once the endpoints require it. Without that: this machine in Development, nobody elsewhere |
| `LocalRequestsOnly` | Only requests straight from this machine, in every environment, even with authorization |
| `Open` | Every request that reaches the endpoints. Only when something in front of them already checks who may see it |

```csharp
builder.Services.AddSubscriptionsDashboard(o => o.Access = DashboardAccess.LocalRequestsOnly);
```

"Straight from this machine" leaves out requests that a proxy passed on. A proxy in front of the app (nginx, IIS, a
container sidecar) often runs on the same machine, so a request that carries forwarding headers (`Forwarded`,
`X-Forwarded-For`, `X-Original-For`, `X-Real-IP`) or comes over a Unix socket or named pipe never counts as local. A
proxy that adds no such header and connects over loopback still looks local, so keep `LocalRequestsOnly` to machines
where no proxy forwards outside requests to the app.

### Signing in, and when the sign-in ends

Opening the dashboard is an ordinary page load, so your app's own sign-in answers it before the dashboard does: a
reader who isn't signed in follows the app's redirect to its sign-in page, and one whose account isn't let in follows
its access-denied redirect (with cookie authentication, `LoginPath` and `AccessDeniedPath`). The shell's script and
style files sit behind the same policy.

The dashboard's reads (`api/...`) never redirect. When a reader's sign-in ends while a page is open, they answer 401
and the dashboard shows **Sign in again** in place of the page; when the account may no longer read it, they answer
403 and the dashboard shows **You don't have access**, with no data. Tell the dashboard where your app signs readers in
and its **Sign in** button goes there, with `ReturnUrl` set to the page the reader was on:

```csharp
builder.Services.AddSubscriptionsDashboard(o => o.SignInPath = "/account/sign-in");
```

`SignInPath` is an address on your app (the path base is added) or a full address. Without it, **Sign in again**
reloads the page, and your app's own redirect takes over.

### When the app is only an API

An API that signs callers in with bearer tokens has no sign-in a browser can use: opening a page can't send a token.
Give the dashboard a cookie sign-in of its own that only its policy names, so the API's default scheme stays as it is:

```csharp
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(/* the API's own sign-in, unchanged */)
    .AddCookie("Dashboard", o =>
    {
        o.Cookie.Name = "__Host-dashboard";
        o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.LoginPath = "/dashboard-sign-in";
        o.AccessDeniedPath = "/dashboard-no-access";
        o.ExpireTimeSpan = TimeSpan.FromHours(8);
        o.SlidingExpiration = true;
    });
builder.Services.AddAuthorization(o => o.AddPolicy("SubscriptionsStaff", p => p
    .AddAuthenticationSchemes("Dashboard")
    .RequireAuthenticatedUser()
    .RequireRole("billing-staff")));
builder.Services.AddSubscriptionsDashboard(o => o.SignInPath = "/dashboard-sign-in")
    .ReadFrom<BillingDbContext>();

app.MapSubscriptionsDashboard("/subscriptions")
   .RequireAuthorization("SubscriptionsStaff");
```

A bearer token doesn't open the dashboard, and the dashboard's cookie doesn't call the API: each policy names its
own scheme. What signs staff in to the cookie is yours to choose:

- your identity provider, the one the API's tokens already come from: add `AddOpenIdConnect("DashboardSignIn", ...)`
  with `SignInScheme = "Dashboard"`, and set the cookie's `ForwardChallenge = "DashboardSignIn"`, so the dashboard
  sends staff to it instead of to `LoginPath`;
- or a sign-in page of your own that checks staff accounts the way your app already does, and calls
  `SignInAsync("Dashboard", ...)` with the staff role. Protect its form with antiforgery, and only follow a local
  `ReturnUrl`.

The sample host runs this way with `--Sample:SignIn=true`, with a small sign-in page and two made-up accounts.

## Keeping the numbers in a cache

Every overview and every list counts rows across all subscribers. On a busy app, keep those numbers for a minute:

```csharp
builder.Services.AddStackExchangeRedisCache(o => o.Configuration = redis); // optional
builder.Services.AddSubscriptionsDashboard()
    .ReadFrom<BillingDbContext>()
    .CacheCounts(); // 60 seconds; or CacheCounts(TimeSpan.FromMinutes(5))
```

`CacheCounts` uses the app's `HybridCache` (it adds one if the app has none): in memory, and also in the app's
distributed cache, such as Redis, when the app registers one, so every server shares the numbers. Only the overview's
numbers and the lists' tab counts are cached. Rows, totals, searches and detail pages are always read live. The
overview says when its numbers are from, and a list whose counts came from the cache says so under its tabs. The
**Refresh** button reads them again and stores the new ones.

Requests that arrive together share one read of the numbers. That read runs in a service scope of its own, so an
`ISubscriberNames` that it uses can't rely on values your middleware stored in the request's scoped services.

## Adding a page from another package

A page is a [custom element](https://developer.mozilla.org/docs/Web/API/Web_components/Using_custom_elements) in a
JavaScript module. The package that brings the page embeds the module and its other files, and registers the page:

```csharp
builder.Services.AddSubscriptionsDashboard()
    .AddPage(new DashboardPage(
        Id: "exports",
        Title: "Exports",
        Element: "acme-exports-page",
        Script: "exports-page.js",
        Assets: new ManifestEmbeddedFileProvider(typeof(ExportsPage).Assembly, "DashboardPage"))
    {
        Group = "Tools",
        Order = 10,
    });
```

| Property | Rule |
| --- | --- |
| `Id` | The page's address, `p/{Id}`: 1 to 64 lower-case letters, digits or hyphens; unique |
| `Title` | The name in the menu; required |
| `Element` | The tag the module defines: lower case, starts with a letter, has a hyphen |
| `Script` | The module's path inside `Assets`; relative, no `..` |
| `Assets` | Where the page's files come from; served under `pages/{Id}/` |
| `Group`, `Order` | Where the page sits in the menu: lower `Order` first, then by title |

A bad value throws `ArgumentException` from `AddPage`. Two pages with one id stop the app from starting
(`OptionsValidationException`).

When the page opens, the dashboard loads the module once, waits for the element to be defined, and places it in its
content area. The element gets:

- `apiBase`, a property: the dashboard's own address, ending in `/`. Build request URLs from it, for example
  `new URL('api/pages', this.apiBase)`.
- `theme`, an attribute: `light` or `dark`, updated when the reader switches (Auto resolves to one of them). List it in
  `observedAttributes` to follow changes.

The module can be plain JavaScript or a bundle from any framework that outputs custom elements (Angular elements,
Lit, Svelte, Vue). Load your own styles inside the element; the dashboard's styles don't reach into a shadow root.

```mermaid
sequenceDiagram
    participant Browser
    participant Dashboard as Dashboard endpoints
    participant Page as Page's files
    Browser->>Dashboard: GET /subscriptions/
    Dashboard-->>Browser: shell (base address filled in)
    Browser->>Dashboard: GET api/pages
    Dashboard-->>Browser: id, title, group, order, element, script
    Browser->>Page: GET pages/exports/exports-page.js
    Page-->>Browser: module that defines acme-exports-page
    Note over Browser: shell creates the element,<br/>sets apiBase and theme
```

## What the endpoints serve

| Address under the prefix | Answer |
| --- | --- |
| `/`, and any address without a file extension | The shell, with `<base href>` set to the dashboard's address; `no-cache` |
| `api/pages` | The page list as JSON |
| Any `api/` address, signed out or refused | 401 or 403, never a redirect to sign in |
| `api/overview`, `api/subscribers`, `api/subscribers/{id}`, `api/invoices`, `api/payments`, `api/providers`, `api/webhooks`, `api/webhooks/{id}` | The pages' data as JSON; lists take `tab`, `provider`, `q` and `page`, and `fresh` skips the cache; `no-store`. 404 without `ReadFrom` |
| `pages/{id}/{path}` | A file of an added page; `no-cache` |
| Other files | The shell's own files; their names carry a content hash, so they are cached for a year |

An added page can read these endpoints too, from `apiBase`; their shape can change between versions.

A sample host with made-up data and one added page is in
[`samples/MasonLab.Subscriptions.Dashboard.Sample`](https://github.com/masonlab-one/subscriptions/tree/main/samples/MasonLab.Subscriptions.Dashboard.Sample).

<!-- nav -->

- Previous: [Writing a payment provider](providers.md)
- [Documentation home](../README.md)
- Next: [Troubleshooting](../troubleshooting.md)
