# Contributing

Thanks for helping. A few rules keep the engine small and dependable:

1. **No I/O in the core.** `MasonLab.Subscriptions` has no package dependencies and never touches a clock, a database
   or the network: every instant is passed in. Storage and payment providers belong in their own packages. Open an
   issue before adding a dependency.
2. **Tests first.** Every behaviour change comes with a test in `tests/`, run on every target framework. A new state
   machine edge also gets a row in the README's edge table.
3. **Layers and files.** The core is four projects: `SharedKernel` (enums, results, constants), `Domain` (entities,
   value objects), `Application` (rules across entities, the provider contract) and `Infrastructure` (provider
   implementations). A layer references only the ones inside it, never a framework. One top-level type per file,
   named after it, with the namespace following the folder. `tests/MasonLab.Subscriptions.Architecture.Tests` checks
   both.
4. **Public API.** Each project tracks its public surface in `src/<project>/PublicAPI.Shipped.txt` and
   `PublicAPI.Unshipped.txt`. A build fails if you add, change or remove a public member without updating them (run
   `dotnet format analyzers src/<project> --diagnostics RS0016` to add new entries). Removing or changing a shipped
   entry is a breaking change.
5. **Providers never retry a POST** unless the provider takes an idempotency key: a retried checkout or refund can
   happen twice. Failures come back as `SubscriptionError` values, not exceptions.
6. **Changelog.** Add a line under `[Unreleased]` in `CHANGELOG.md`.

## Contributor License Agreement

Before your first pull request is merged, the CLA Assistant bot asks you to sign the
[Contributor License Agreement](https://github.com/masonlab-one/subscriptions/blob/main/CLA.md) with one comment. You keep your copyright; the agreement lets MasonLab keep
offering the project under MIT OR Apache-2.0 and under other licences later.

## Reporting security issues

See [SECURITY.md](https://github.com/masonlab-one/subscriptions/blob/main/SECURITY.md). Please don't open a public issue.

## Build and test

You need the .NET 11 SDK (it builds the .NET 10 target too).

```sh
dotnet test
```

The EF Core tests run on SQLite always, and on each server database whose connection string is set (each test class
creates and drops its own database). CI sets all four and fails if one is missing:

```sh
docker run -d -p 5432:5432 -e POSTGRES_PASSWORD=postgres postgres:17
docker run -d -p 1433:1433 -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD=Test_Pass_123 mcr.microsoft.com/mssql/server:2022-latest
docker run -d -p 3306:3306 -e MYSQL_ROOT_PASSWORD=root mysql:8.4
docker run -d -p 1521:1521 -e ORACLE_PASSWORD=sysTest1 -e APP_USER=subs -e APP_USER_PASSWORD=subsTest1 gvenzl/oracle-free:23-slim

export SUBSCRIPTIONS_TEST_POSTGRES="Host=localhost;Username=postgres;Password=postgres"
export SUBSCRIPTIONS_TEST_SQLSERVER="Server=localhost;User Id=sa;Password=Test_Pass_123;TrustServerCertificate=True"
export SUBSCRIPTIONS_TEST_MYSQL="Server=localhost;User Id=root;Password=root"
export SUBSCRIPTIONS_TEST_ORACLE="User Id=subs;Password=subsTest1;Data Source=localhost:1521/FREEPDB1"
dotnet test
```

Library code never hand-writes SQL: a feature that needs it is a feature that breaks on some database.

The build treats warnings as errors, and `dotnet format --verify-no-changes` must be clean.

## Releasing (maintainers)

1. Move every line from `PublicAPI.Unshipped.txt` into `PublicAPI.Shipped.txt` (keep the `#nullable enable` header in
   both). Previews before 1.0.0 may keep them unshipped.
2. Rename `[Unreleased]` in `CHANGELOG.md` to the new version and date, and add a fresh `[Unreleased]` section.
3. Merge to `main`, then create a release with a tag `vX.Y.Z` on `main`. The `release` workflow tests, packs every
   package under `src/` with that version and publishes them to nuget.org after the `nuget` environment approval.
