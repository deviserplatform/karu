# Tasks: add-dispatch-release

Start after the decision-maker accepts ADR-0041. The branch builds on add-nuget-distribution.

## Dependency overview

    wave 1:  1 Release workflow (after add-nuget-distribution groups 1–2)
    wave 2:  2 Docs (after 1)
    wave 3:  3 Release check (after the merge; by hand)

Shared rules:
- Read AGENTS.md, proposal.md, design.md and the delta spec first.
- Commit each group as `add-dispatch-release: group <n>`.
- No new NuGet or npm package.

## 1. Release workflow

Dependencies: add-nuget-distribution groups 1–2 (the `nuget` job and the CLI tool steps).

Files:
- `.github/workflows/release.yml`:
  - the header comment and the triggers;
  - `concurrency`;
  - the `version` job (design D1, D2);
  - the `release` job: re-check, then `gh release create --target` (D3, D4);
  - the `nuget` job's `if` (D5).
- `tests/Karu.Tools.Tests/ReleaseWorkflowTests.cs`

- [x] 1.1 Trigger, inputs and concurrency of design D1. Remove the `push: tags` trigger.
- [x] 1.2 The `version` job checks of design D2:
  - SemVer;
  - `main` only and no existing tag, unless `dry_run` is set.
  - The input goes through `env`, and no pipe is used.
- [x] 1.3 The `release` job re-checks the tag, then creates the tag and release with `--target "$SHA"`. The `release` and `nuget` jobs run only when `dry_run` is false.
- [x] 1.4 Tests:
  - the trigger and its inputs;
  - concurrency;
  - the version script's checks and that it reads the input through `env`;
  - the `release` re-check and command, with no `--verify-tag`;
  - both `if`s;
  - `github.token` only in `version` and `release`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Tools.Tests --filter "FullyQualifiedName~WorkflowTests"`.

## 2. Docs

Dependencies: after group 1.

Files:
- `README.md`: the Releases section (Run workflow, dry run, what is checked) and step 3 of "Publishing to nuget.org"
- `docs/adr/0029-release-distribution.md` (Versioning: a pointer to ADR-0041)
- `docs/adr/0039-nuget-trusted-publishing.md` (Job: a pointer to ADR-0041)
- `openspec/changes/add-nuget-distribution/tasks.md`: task 4.2 releases with whichever flow is on `main`

- [x] 2.1 README Releases section: how to release, how to dry-run, and what to do when a run fails.
- [x] 2.2 ADR pointers. The release check of add-nuget-distribution works with either flow.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Tools.Tests`.

## 3. Release check

Dependencies: after the merge to `main`, and after add-nuget-distribution is archived.

- [ ] 3.1 Run Release with `dry_run` checked on a branch: it builds and smoke-tests, and creates no tag and no release.
- [ ] 3.2 Run Release with the next version on `main`:
  - the tag points at the run's commit;
  - the GitHub Release has every file;
  - `nuget` publishes.
- [ ] 3.3 Run it again with the same version: the `version` job fails, naming the tag.
- [ ] 3.4 Set ADR-0041 to accepted. Update the Purpose of `openspec/specs/release-packaging/spec.md` ("from a pushed `vX.Y.Z` tag" becomes "from a run of the Release workflow on `main`"). Archive this change after add-nuget-distribution.

Test: the workflow runs in 3.1–3.3.
