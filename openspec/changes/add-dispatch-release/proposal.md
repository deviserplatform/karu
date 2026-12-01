# Proposal: add-dispatch-release

Implementation order: after add-nuget-distribution, whose `release.yml` (the `nuget` job and the CLI tool steps) this change builds on. Archive it after add-nuget-distribution: both change the release workflow's trigger and permissions requirement.

## Why

A release is cut today by pushing a `vX.Y.Z` tag from a maintainer's machine. Branch protection on `main` does not cover tags, so:
- **Any commit can be released.** A tag can point at a commit that is not on `main` and never passed CI, such as a local commit or another branch.
- **A failed build leaves a tag behind.** When a smoke test fails, the tag still exists and must be deleted and pushed again. A tag deleted on GitHub (for example with its release) makes the rerun fail on `--verify-tag`, which happened with v0.1.2.
- **The Releases page is a trap.** Creating a release there creates the tag, which starts the workflow, whose `release` job then fails with "a release with the same tag name already exists" (v0.1.2).
- **Releasing needs local tools.** A maintainer needs Git, a clone and push access to tags.

## What Changes

- **Started from GitHub only.** `release.yml` loses its `push: tags` trigger. A maintainer runs **Actions > Release > Run workflow** and types the version, for example `0.1.3`. A `dry_run` checkbox builds and smoke-tests without publishing. It replaces today's manual run and its `0.0.0-ci.<run number>` version.
- **Checks before building.** The `version` job validates the version, and for a real release it also requires:
  - the run is on `main`;
  - the tag `v<version>` does not exist yet.
- **The released commit is the commit built.** Every job builds the commit `main` pointed at when the run started (`github.sha`), even if `main` moves during the run.
- **The tag comes last.** The `release` job creates the tag `v<version>` on that commit together with the GitHub Release (`gh release create --target`), only after every smoke test passed. The `nuget` job then publishes as today.
- **One release at a time.** The workflow uses the concurrency group `release`, which never cancels a running release.
- **Docs.** The README's Releases section and its nuget.org setup describe the new flow. ADR-0029 and ADR-0039 point to the new ADR.

## Decisions relied on

- ADR-0029: release bundles, packages and smoke tests, unchanged. Its "Versioning" bullet (releases cut by pushing a tag) is amended.
- ADR-0039: trusted publishing. Unchanged, because the nuget.org policy checks repository, workflow file and environment, not the ref.
- ADR-0041 (new, proposed): releases are started by hand on `main`, and the workflow creates the tag.

## Models touched

- Application model, UI model and infrastructure model: none.
