---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# YAML scenario tests, C# unit tests for extensions, Playwright smoke tests per template

## Context and Problem Statement

BAs own the model and need to test it without code (question 21). Developers test extensions. Templates need browser coverage.

## Decision Drivers

* BAs write tests without code
* Tests express intent
* Run in CI

## Considered Options

* YAML scenario tests, C# unit tests for extensions, Playwright smoke tests per template
* Generated tests
* External tests only

## Decision Outcome

Chosen option: "YAML scenario tests, C# unit tests, Playwright smoke tests". A given/when/expect scenario is data, not logic. The runtime runs scenarios against a fresh SQLite database in CI; Playwright smoke tests cover each page template. Smoke tests run against the built app and a stub or test-mode runtime with a reset endpoint; CI uses an image with Playwright's system dependencies (installing them needs root).

### Consequences

* Good, because BAs own their tests
* Good, because each layer has a fitting test type
* Bad, because the scenario format and runner must be built

## Pros and Cons of the Options

### YAML scenario tests, C# unit tests for extensions, Playwright smoke tests per template

* Good, because BAs test without code
* Good, because scenarios are data, not logic

### Generated tests

* Bad, because they test the generator, not the intent

### External tests only

* Bad, because developers would own every test

## More Information

* Source: design plan decision D17, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 2.
* Amended 2026-10-29 with the Phase 0 spike findings: [spikes/angular-renderer/FINDINGS.md](../../spikes/angular-renderer/FINDINGS.md) (26 tests in about 20 seconds at two viewports caught real problems).

* Implemented by add-scenario-tests (Phase 5.2, build step 9): optional feature scenario files,
  positioned KARU328 validation, `karu test <folder> [feature]`, real engine execution in private
  migrated SQLite databases, fixed business clocks and explicit persisted users. Developers build
  extension projects before running; the runner does not build them. See the
  [format](../design/scenario-test-format.md) and [commands](../../CONTRIBUTING.md#model-scenarios).
* The executable backoffice sample covers catalogue and customers, including ManagerReview then
  FinanceReview. The full design pilot has only schema/context projection checks for order examples;
  its missing business contracts are not built or executed. Assertions do not cover counts, absence,
  tombstones, queries or audit. Jobs, escalation workers, OIDC and external delivery do not start in
  scenario runs. External channels remain follow-up work.
* CI (`.github/workflows/ci.yml`, add-ci-and-governance) runs `karu test` on the backoffice sample and the Playwright suite on every push and pull request.
