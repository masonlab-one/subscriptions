# Releasing

For maintainers. Package users do not need this page.

## Version names

`1.2.0-preview.1` for a test build, `1.2.0-rc.1` when only fixes will follow, then `1.2.0`. The
[release check](https://github.com/masonlab-one/.github/tree/main/release-check) refuses any other name before
anything is built.

## Steps

1. Move every line from `PublicAPI.Unshipped.txt` into `PublicAPI.Shipped.txt` (keep the `#nullable enable` header in
   both). Previews before 1.0.0 may keep them unshipped.
2. Rename `[Unreleased]` in `CHANGELOG.md` to the new version and date, and add a fresh `[Unreleased]` section.
3. Merge to `main`, then create a release with a tag `vX.Y.Z` on `main`. Tick **Set as a pre-release** for a
   preview or release candidate. The `release` workflow runs the release check, tests, and packs every package under
   `src/` with that version. Once that passes, it asks for the `nuget` environment approval and publishes them to
   nuget.org.

After the packages are published, the `issues` workflow comments the version on every issue fixed in the release and
closes them.
