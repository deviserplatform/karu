# Spec Delta: release-packaging

## REMOVED Requirements

### Requirement: Release workflow triggers and permissions
**Reason**: releases are no longer started by pushing a tag (ADR-0041).
**Migration**: replaced by "Release workflow start and permissions".

### Requirement: Release version
**Reason**: the version comes from the run's `version` input, not from a tag.
**Migration**: replaced by "Release version input".

### Requirement: GitHub Release contents
**Reason**: the `release` job now creates the tag, so `--verify-tag` no longer applies.
**Migration**: replaced by "GitHub Release and tag".

## ADDED Requirements

### Requirement: Release workflow start and permissions
`.github/workflows/release.yml` SHALL start only by `workflow_dispatch`, with inputs `version` (required string) and `dry_run` (boolean, default false), in concurrency group `release` that never cancels a running release.
- Workflow-level `permissions: contents: read`. Only `release` may add `contents: write`, only `nuget` `id-token: write`.
- `release` and `nuget` MUST run only when `dry_run` is false.
- The only secret is `NUGET_USER`; `github.token` reaches scripts through `env`.

#### Scenario: Started by hand only
- **GIVEN** the committed `release.yml`
- **WHEN** a test parses it
- **THEN** its only trigger is `workflow_dispatch` with the inputs `version` and `dry_run`, and a pushed tag starts nothing

#### Scenario: Read-only except the release job
- **GIVEN** the committed `release.yml`
- **WHEN** a test parses it
- **THEN** only `release` has `contents: write`, and its `if` requires `dry_run` to be false
- **AND** the only `secrets.` expression in the text is `secrets.NUGET_USER`

#### Scenario: OIDC token only in the nuget job
- **GIVEN** the committed `release.yml`
- **WHEN** a test parses it
- **THEN** only `nuget` has `id-token: write`, next to `contents: read` and nothing else, and its `if` requires `dry_run` to be false

#### Scenario: Dry run publishes nothing
- **GIVEN** a run with `version` `0.1.3` and `dry_run` checked, on any branch
- **WHEN** it finishes
- **THEN** the bundles and packages are workflow artifacts with version `0.1.3`, `release` and `nuget` are skipped, and no tag is created

### Requirement: Release version input
The `version` job SHALL take the version from the `version` input through `env`, without one leading `v`.
- It MUST fail unless the version is `<major>.<minor>.<patch>` with an optional `-<prerelease>` suffix.
- Unless `dry_run` is set, it MUST fail when the run is not on `refs/heads/main`, or when the tag `v<version>` already exists.
- A version with a `-` suffix is a prerelease. Local builds report `0.0.0-dev`.

#### Scenario: Prerelease version
- **GIVEN** a run on `main` with `version` `0.2.0-rc.1`
- **WHEN** the workflow runs
- **THEN** every bundle and package carries version `0.2.0-rc.1` and the GitHub Release is marked as a prerelease

#### Scenario: Malformed version
- **GIVEN** a run with `version` `1.2`
- **WHEN** the workflow runs
- **THEN** the `version` job fails and nothing is built or published

#### Scenario: Version already released
- **GIVEN** the tag `v0.1.2` exists
- **WHEN** a run on `main` has `version` `0.1.2` and `dry_run` unchecked
- **THEN** the `version` job fails naming the tag, and nothing is built

#### Scenario: Release from another branch
- **GIVEN** a run on branch `feat/x` with `dry_run` unchecked
- **WHEN** the workflow runs
- **THEN** the `version` job fails, while the same run with `dry_run` checked builds and smoke-tests

### Requirement: GitHub Release and tag
The `release` job SHALL download every bundle and package and write `SHA256SUMS.txt` over them. It MUST check again that the tag `v<version>` does not exist. It then runs `gh release create v<version> --target <github.sha> --generate-notes` with all of those files, plus `--prerelease` for a prerelease version. That creates the tag on the commit every job built.

#### Scenario: Checksums cover every file
- **GIVEN** a published release
- **WHEN** a user runs `sha256sum -c SHA256SUMS.txt` in a folder with the downloaded files
- **THEN** every bundle and package verifies

#### Scenario: No tag for a failed build
- **GIVEN** a run on `main` for `0.1.3` whose bundle smoke test fails
- **WHEN** the run ends
- **THEN** `release` and `nuget` are skipped, and the tag `v0.1.3` does not exist, so the version can be run again after a fix

#### Scenario: Tag on the built commit
- **GIVEN** a run on `main` that started at commit `A`, and a merge that moves `main` to `B` during the run
- **WHEN** the release is created
- **THEN** the tag `v<version>` points at `A`, the commit every job built
