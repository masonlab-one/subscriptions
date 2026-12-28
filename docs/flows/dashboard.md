# Dashboard

_Step 20 of 21 in the [reading order](../README.md#reading-order)._

`MasonLab.Subscriptions.Dashboard` serves a dashboard from your own ASP.NET Core app. The pages are built into the
package, so your app needs no Node or front-end build. Other packages can add pages of their own, and they show in the
same menu.

> The package is not on NuGet yet. This first part is the dashboard's frame and the way pages are added; the
> read-only pages (subscribers, states, upcoming renewals, failed webhooks) come next.

## Setup

```csharp
builder.Services.AddSubscriptionsDashboard();

var app = builder.Build();
app.MapSubscriptionsDashboard("/subscriptions");
```

The dashboard is then at `/subscriptions/`. It follows the app's path base, so behind `/app` it is at
`/app/subscriptions/`.

## Who can open it

The dashboard shows billing data, so it never answers everyone by accident. Put your own authorization on its
endpoints:

```csharp
app.MapSubscriptionsDashboard("/subscriptions")
   .RequireAuthorization("BillingAdmins");
```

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
- `theme`, an attribute: `light` or `dark`, updated when the reader switches. List it in `observedAttributes` to
  follow changes.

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
| `pages/{id}/{path}` | A file of an added page; `no-cache` |
| Other files | The shell's own files; their names carry a content hash, so they are cached for a year |

A sample host with one added page is in
[`samples/MasonLab.Subscriptions.Dashboard.Sample`](https://github.com/masonlab-one/subscriptions/tree/main/samples/MasonLab.Subscriptions.Dashboard.Sample).

<!-- nav -->

- Previous: [Writing a payment provider](providers.md)
- [Documentation home](../README.md)
- Next: [Troubleshooting](../troubleshooting.md)
