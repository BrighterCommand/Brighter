---
id: 0098-publish-to-nuget-with-trusted-publishing
title: "Publish to NuGet with Trusted Publishing"
status: Proposed
author:
  - "Toby Henderson"
created: 2026-12-26
summary: "Version tags publish to nuget.org from their own workflow, release.yml, which exchanges a GitHub OIDC token for a one-hour NuGet key instead of reading a stored NUGET_KEY. A job waits for the core tests in ci.yml, then a second job in the protected nuget environment builds, attests and pushes the packages. ci.yml no longer publishes to nuget.org, and its token is read-only except in the build job, which pushes to GitHub Packages."
tags:
  - "meta"
  - "security"
---

# 98. Publish to NuGet with Trusted Publishing

Date: 2026-12-26

## Status

Proposed

## Context

A version tag publishes Brighter's packages to nuget.org with an API key stored in the `NUGET_KEY` repository secret. Since 17 August 2026, nuget.org limits a new key to 30 days, and every older key expired on 1 November 2026. A maintainer must now replace the secret about once a month, or the next release fails. Anyone who obtains the key can publish packages as Brighter until it expires.

This is [issue #4134](https://github.com/BrighterCommand/Brighter/issues/4134).

### Terms

- **Trusted Publishing**: nuget.org accepts a token that proves which GitHub workflow is running, in place of a stored key.
- **OIDC token**: the short-lived, signed token that GitHub issues to a job. It names the repository, the workflow file and the environment.
- **Trusted publisher policy**: the record on nuget.org that says which repository, workflow file and environment may publish for a package owner.
- **Environment**: a GitHub setting that a job runs under. It can require a person to approve the job before it starts.
- **Provenance attestation**: a signed record that a file with a given hash was built by a given workflow run.

### Scope

This ADR decides how a version tag publishes packages to nuget.org. It does not change the package versions, the package contents or the pre-release packages that `ci.yml` pushes to GitHub Packages.

### The forces

- The job that can request an OIDC token can publish as Brighter, so it must run as little other code as possible.
- nuget.org matches the workflow file name, so the publishing workflow needs a stable file of its own.
- MinVer takes the version from the git tag, so the build needs the full tag history.
- `src/Directory.Build.props` creates packages during a CI build. A separate `dotnet pack` would be a second way to produce them.

## Decision

**A version tag runs `.github/workflows/release.yml`, which publishes to nuget.org with a key that it requests for that run.**

The workflow has two jobs. `core-tests` waits for the `build` job of `ci.yml` to pass for the same tag. `publish` then runs in the `nuget` environment. No other workflow can publish to nuget.org.

### The mechanism, end to end

```mermaid
sequenceDiagram
    actor M as Maintainer
    participant G as GitHub Actions
    participant N as nuget.org
    M->>G: push a version tag
    G->>G: wait for the core tests in ci.yml
    G->>M: ask for approval (nuget environment)
    M->>G: approve
    G->>G: build the packages and attest them
    G->>N: send the OIDC token
    N->>N: match repository, file and environment
    N->>G: return a key that lasts one hour
    G->>N: push the packages
```

- If the core tests fail, `publish` never starts and nobody is asked for approval.
- The broker and database tests do not block a release. The approver checks them in the `ci.yml` run for the tag. The live AWS, Azure and Google Cloud jobs do not run on tags, so the approver checks those in the latest run on master.
- The `publish` job requests the key after the build, so a slow build cannot use up the key's hour.
- The `core-tests` job reads the result from `ci.yml`, so the list of core tests stays in one place.
- The `publish` job does not use the NuGet cache, so a cache entry written by another workflow cannot reach a release.
- A second run is safe, because the push skips versions that nuget.org already has.

### Permissions

| Workflow | Job | Token permissions |
| --- | --- | --- |
| `release.yml` | `core-tests` | `actions: read` |
| `release.yml` | `publish` | `contents: read`, `id-token: write`, `attestations: write` |
| `ci.yml` | `build` | `contents: read`, `packages: write` |
| `ci.yml` | every other job | `contents: read` |

`ci.yml` no longer puts `GITHUB_TOKEN` in the environment of every job. Only the step that pushes to GitHub Packages receives it.

Both jobs that hold a write permission pin their actions to commit SHAs. Dependabot updates the pins.

### Settings outside the repository

- A nuget.org owner of the packages creates the policy for `BrighterCommand/Brighter`, `release.yml` and `nuget`.
- A repository admin creates the `nuget` environment with required reviewers, and sets the `NUGET_USER` variable to the nuget.org profile name of the person who created the policy.

## Consequences

### Positive

- There is no NuGet key to store, rotate or leak.
- A person approves each release before any of its code runs.
- Test jobs run with a read-only token.

### Negative

- Releases depend on settings in GitHub and nuget.org that the repository cannot show or check.
- The `core-tests` job holds a runner while it waits for `ci.yml`.
- `ci.yml` and `release.yml` each build a version tag. The copies on GitHub Packages and nuget.org are separate builds, so their hashes differ.
- nuget.org adds its own signature to each package. The attestation matches the file that was pushed, not the file that nuget.org serves.

### Risks and Mitigations

- **Someone renames `release.yml` or the environment.** nuget.org then refuses the key. A comment at the top of the workflow says so.
- **Someone renames the `build` job in `ci.yml`.** `core-tests` then finds no result, times out and blocks the release.
- **The first release fails because a setting is missing.** Keep `NUGET_KEY` until one release has succeeded.
- **The environment does not exist when a tag is pushed.** GitHub then creates it with no reviewers, so an admin must create it first.
- **A 9.x release is needed.** A tag runs the workflows in its own commit, so `release/9X` needs this change before `NUGET_KEY` is removed.

## Alternatives Considered

- **Replace the key every 30 days.** This needs no code, but a missed rotation stops a release, and the key can still leak.
- **Add Trusted Publishing to the `release` job in `ci.yml`.** nuget.org would then trust the file that also runs every pull request's tests. A separate file keeps the trusted workflow short enough to review.
- **Download the packages that `ci.yml` built.** This would avoid the second build. It would also make the release depend on files from a job that runs third-party test code.
- **Run the core tests in `release.yml`.** This would repeat the list of test projects in `ci.yml`, and the two lists could drift apart.
- **Wait for every job in `ci.yml`.** The Azure and Google Cloud jobs fail often on master, so they would stop releases.
- **Use a reusable workflow.** The OIDC token then names both the calling and the called workflow, which makes the policy harder to match and to understand.

## References

- [Trusted Publishing on nuget.org](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing)
- [NuGet API key lifetime change, August 2026](https://devblogs.microsoft.com/dotnet/strengthening-nuget-supply-chain-security-reducing-api-key-lifetime/)
- [How to release](../run/HowToRelease.md)
