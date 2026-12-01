---
status: proposed
date: 2026-11-30
decision-makers: Karthick
---

# Publish the extension SDK to nuget.org with trusted publishing

## Context and Problem Statement

ADR-0029 ships the six extension SDK packages as `.nupkg` files on each GitHub Release and leaves "a NuGet registry" as a follow-up. An application team therefore downloads the files of its release into a folder, commits it or fetches it in CI, and maps `Karu.*` to that folder in `NuGet.Config` (user guide, [Extensions](../guide/build/extensions.md)). Each upgrade repeats those steps. Where do the packages go, and how does the release workflow authenticate to the registry?

## Decision Drivers

* An extension project restores the Karu packages like any other package, with no folder or extra package source
* No long-lived credential in the repository or in GitHub settings that can leak, expire or need rotating
* The registry gets the same files the release smoke test checked (ADR-0029), and nothing else
* Open-source tooling and free accounts only (AGENTS.md)
* A failed or repeated publish can be rerun from GitHub Actions without local tools

## Considered Options

* nuget.org with trusted publishing (GitHub OIDC)
* nuget.org with a stored API key
* GitHub Packages
* No registry: keep the GitHub Release files only (ADR-0029 as it stands)

## Decision Outcome

Chosen option: "nuget.org with trusted publishing", following [Trusted Publishing on nuget.org](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing).

* **Job.** `.github/workflows/release.yml` gets a sixth job, `nuget`. It runs only for a release (a pushed tag; since ADR-0041, a run that is not a dry run), after the `release` job has created the GitHub Release, and pushes the `packages` artifact of the same run. It does not check out or build anything.
* **Authentication.** The job has `id-token: write` (and `contents: read`), nothing more. `NuGet/login` (pinned by commit, v1.2.0) exchanges the job's GitHub OIDC token for a nuget.org API key that is valid for one hour. The key is requested right before the push, masked in the log, and handed to `dotnet nuget push` through `env`.
* **Policy.** On nuget.org, a trusted publishing policy names repository owner `karthicksundararajan`, repository `karu`, workflow file `release.yml` and environment `nuget`. Only that workflow file, running in that environment, can publish.
* **Environment.** The GitHub environment `nuget` holds the one secret, `NUGET_USER`: the nuget.org profile name (not the email address) of the user who created the policy. A deployment rule can limit the environment to `v*` tags (to the branch `main` since ADR-0041), and required reviewers can gate each publish.
* **Idempotent.** The push uses `--skip-duplicate`, so rerunning the job after a partial failure publishes the rest and skips what is already there.
* **Order.** The GitHub Release comes first. A nuget.org version cannot be deleted, only unlisted, so it is pushed last, once everything else succeeded.
* **Prereleases.** A `-suffix` tag publishes prerelease packages. NuGet hides them unless a consumer asks for prereleases.
* **Unchanged.** The `.nupkg` files stay on the GitHub Release, so the folder setup still works, including for v0.1.0, which predates this decision.

### Consequences

* Good, because extension projects reference `Karu.Extensions.Sdk` by version and restore it from nuget.org, with no `NuGet.Config` changes.
* Good, because there is no API key to store, rotate or leak. The OIDC token is single-use, and the API key lasts one hour.
* Good, because the policy binds publishing to one workflow file in one environment of one repository. After the first publish, nuget.org also records the repository and owner IDs, so a deleted and re-created repository of the same name cannot publish.
* Bad, because of the one-time manual setup: the nuget.org policy and the `nuget` environment with its `NUGET_USER` secret (README, "Publishing to nuget.org").
* Bad, because a new policy is only temporarily active for 7 days until its first successful publish. If no release is tagged in that window, the policy must be restarted on nuget.org before the next release.
* Bad, because the policy stops working if its creator leaves the owning nuget.org organisation, until they are added back.
* Bad, because published versions are permanent on nuget.org. A bad release can only be unlisted and superseded.

## Pros and Cons of the Options

### nuget.org with trusted publishing

* Good, because it is the default feed of every .NET SDK
* Good, because there are no stored credentials
* Bad, because of the one-time policy setup and the 7-day activation window

### nuget.org with a stored API key

* Good, because it has worked for years and needs no policy
* Bad, because a long-lived key sits in repository secrets, has to be rotated before it expires, and works from anywhere if it leaks

### GitHub Packages

* Good, because `GITHUB_TOKEN` can publish with no other account
* Bad, because consumers must authenticate to restore, even for a public package, and add a package source

### No registry

* Good, because nothing changes
* Bad, because every application repository keeps a package folder and repeats the download on each upgrade

## More Information

* ADR-0029: release bundles and the six SDK packages. This ADR settles its "NuGet registry" follow-up.
* Not decided here: package signing, a package README and icon, symbol packages, and reserving the `Karu` ID prefix on nuget.org.
