# Design: add-dispatch-release

## Context

- `.github/workflows/release.yml` (after add-nuget-distribution):
  - triggers: `push: tags: v*` and `workflow_dispatch` without inputs;
  - the `version` job derives the version from `github.ref_name`. A run that is not for a tag gets `0.0.0-ci.<run number>`;
  - `release` and `nuget` run only for a pushed tag. `release` runs `gh release create "$TAG" ... --verify-tag`, which needs the tag to exist already.
- `tests/Karu.Tools.Tests/ReleaseWorkflowTests.cs` pins the triggers, the version script, the `release` command and each job's `if`. Its no-masked-failure test forbids `|` in every `run`, except as `||`.
- GitHub: a ref created with the workflow's `GITHUB_TOKEN` starts no other workflow run. `actions/checkout` checks out `github.sha`, the commit the run started on, in every job.

## Goals / Non-Goals

**Goals:**
- start a release from GitHub with a version;
- release only a commit of `main`, and exactly the commit every job built;
- create the tag only for a build that passed;
- keep a dry run.

**Non-Goals:**
- release notes beyond `--generate-notes`;
- a version bump commit;
- a tag ruleset, which a private repository on the Free plan cannot have;
- changes to the build, smoke-test or `nuget` steps.

## Decisions

### D1. Trigger and inputs

```yaml
on:
  workflow_dispatch:
    inputs:
      version:  { description: ..., required: true, type: string }
      dry_run:  { description: ..., type: boolean, default: false }
concurrency:
  group: release
  cancel-in-progress: false
```

- **Input name.** `dry_run` uses an underscore, so expressions read `inputs.dry_run` without quoting.
- **No `push` trigger at all.** A pushed tag starts nothing, so the only way to release is the checked run.
- **One release at a time.** A second run waits for the first and is never cancelled.

### D2. Checks in the `version` job

The input reaches the script through `env` (`VERSION_INPUT`), never inline, so it cannot inject shell.

1. **SemVer.** Strip one leading `v`, so typing `v0.1.3` still works. The result must match `^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$`.
2. **Real releases only, i.e. `dry_run` false:**
   - `github.ref` must be `refs/heads/main`;
   - the tag `v<version>` must not exist. The job lists `gh api repos/<repo>/git/matching-refs/tags/v<version> --jq '.[].ref'`. That endpoint answers 200 with a prefix-matched list, so `v0.1.3-rc.1` also matches `v0.1.3`. Bash then compares each line to `refs/tags/v<version>`, with no pipe. An API failure fails the job (`bash -e`), so a GitHub hiccup cannot let a release through unchecked.
3. **Outputs.** `version` and `prerelease`, as before.

A dry run may run on any branch and any version, and checks no tag. It is for testing a branch before merging.

### D3. The commit

Every job checks out `github.sha`, the default of `actions/checkout`. `release` passes the same `github.sha` as `--target`. A merge to `main` during the run therefore changes neither what is built nor what is tagged.

### D4. Tag and release in one call

`release` runs:

```
gh release create "v$VERSION" dist/* --repo "$REPOSITORY" --target "$SHA" --title "Karu v$VERSION" --generate-notes [--prerelease]
```

- **Tag.** GitHub creates the tag `v$VERSION` on `$SHA` with the release.
- **`--verify-tag` goes.** It requires an existing tag, the opposite of what we want now.
- **Re-check first.** If a tag of that name already existed, `gh` would attach the release to it, wherever it points. So `release` repeats the tag check of D2 right before this call. That closes the window between the `version` job and the end of the build, during which someone could still push a tag by hand.

The tag is created with `GITHUB_TOKEN` and starts no other run. Nothing triggers on tags any more, so that is fine.

### D5. `nuget`

Only its `if` changes: `!inputs.dry_run` instead of the tag check. Trusted publishing is unaffected, because the nuget.org policy matches repository owner, repository, workflow file and environment, not the ref.

### D6. Version of a dry run

A dry run builds with the typed version. The old `0.0.0-ci.<run number>` goes away: a dry run of `0.1.3` produces the exact files a release of `0.1.3` would, which is what a dry run is for.

## Risks / Trade-offs

- **Who can release.** Anyone with write access can run the workflow, as anyone with write access could push a tag before. The difference is that a release now always comes from `main`. Required reviewers on the `nuget` environment, where the plan allows environments, add an approval step before publishing.
- **Typed version.** A typo such as `1.3.0` for `0.1.3` passes the checks. Mitigation: the run summary shows the version, and a dry run first is the documented habit for a new minor version.
- **Tag ruleset.** Tags can still be pushed by hand. They no longer release anything, but they can block a version: the tag check refuses it. Deleting the stray tag unblocks it.
