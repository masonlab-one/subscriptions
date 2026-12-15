# Security policy

## Supported versions

Only the latest released version on nuget.org gets security fixes. Before 1.0.0, that is the latest 0.x release.

## Reporting a vulnerability

Please **don't** open a public issue. Report it privately through GitHub's
[private vulnerability reporting](https://github.com/masonlab-one/subscriptions/security/advisories/new).

Include what you found, how to reproduce it, and which version it affects. We aim to reply within 5 working days and to
agree a disclosure date with you.

## Scope

In scope: the `MasonLab.Subscriptions` package in this repository. The package does no I/O: it never stores data, calls
a payment provider or reads configuration. Report issues in your storage, webhook or provider code to their own owners.
