---
status: proposed
date: 2026-12-01
decision-makers: Karthick
---

# Start releases from a workflow run on main; the workflow creates the tag

## Context and Problem Statement

ADR-0029 cuts a release by pushing a SemVer tag `vX.Y.Z`. Branch protection on `main` does not cover tags, and v0.1.2 showed how that goes wrong:
- A tag can point at any commit, including one that is not on `main` or never passed CI.
- A failed build leaves its tag behind.
- A release created on GitHub's Releases page creates the tag. The workflow then fails, because the release it wants to create already exists.
- Deleting that release on GitHub also deleted the tag, so the rerun failed with "tag doesn't exist".

How should a maintainer start a release, so that only a commit of `main` that passed every smoke test is ever tagged and published?

## Decision Drivers

* Only a commit of `main` is released, and exactly the commit that was built and smoke-tested
* No tag exists for a build that failed
* Releasing needs a browser, not a local clone and push access to tags
* Works on a private repository on the GitHub Free plan, which has no tag rulesets and no environments
* A dry run is still possible

## Considered Options

* A `workflow_dispatch` run with a version input; the workflow creates the tag
* Keep tag pushes, and fail when the tagged commit is not on `main`
* Keep tag pushes, protected by a tag ruleset
* A release-automation tool that opens a release pull request (release-please or similar)

## Decision Outcome

Chosen option: "a `workflow_dispatch` run with a version input; the workflow creates the tag".

* **Start.** A maintainer runs **Actions > Release > Run workflow** on `main` and types the version, such as `0.1.3`. A `dry_run` checkbox builds and smoke-tests without publishing, on any branch. There is no tag trigger.
* **Checks first.** Before anything is built, the `version` job:
  - validates the version;
  - for a real release, refuses unless the run is on `main` and the tag `v<version>` does not exist.
* **The built commit is the tagged commit.** Every job checks out `github.sha`, and the `release` job creates the tag on it with the GitHub Release (`gh release create --target`). It does that only after every smoke test passed, and after checking the tag again.
* **One at a time.** The concurrency group `release` queues a second run and never cancels a running release.
* **Unchanged.** The bundles, packages, smoke tests, checksums and trusted publishing (ADR-0039) stay as they are. The nuget.org policy does not check the ref.

Built in change add-dispatch-release.

### Consequences

* Good, because a release is always a commit of `main`, and its tag exists only if the build passed.
* Good, because a failed run leaves nothing to clean up: fix `main`, then run the same version again.
* Good, because nobody needs to push tags, and the Releases page is no longer a way to start a release by mistake.
* Bad, because the version is typed by hand. A typo that is still valid SemVer passes the checks. A dry run first, and the version shown in the run, mitigate it.
* Bad, because tags can still be pushed by hand. They no longer release anything, but a stray `v<version>` tag blocks that version until it is deleted.
* Neutral, because anyone with write access can still release, as they could push a tag before. Environment reviewers on `nuget` can add an approval where the plan allows environments.

## Pros and Cons of the Options

### workflow_dispatch with a version input

* Good, because it meets every driver
* Bad, because of the typed version

### Tag pushes with an "on main" check

* Good, because it is a small change
* Bad, because a failed build still leaves a tag, and releasing still needs a clone and tag pushes

### Tag pushes with a tag ruleset

* Good, because GitHub enforces who may create `v*` tags
* Bad, because rulesets on private repositories need a paid plan, and a failed build still leaves a tag

### Release pull request tool

* Good, because versions and changelogs come from commit messages
* Bad, because it adds a third-party action and a commit convention the repository does not use

## More Information

* ADR-0029: release bundles and packages. This ADR amends its "Versioning" bullet.
* ADR-0039: nuget.org with trusted publishing, unchanged.
