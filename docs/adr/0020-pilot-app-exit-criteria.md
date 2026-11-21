---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# Pilot app and MVP exit criteria

## Context and Problem Statement

Each phase gate should be tested against real requirements, so a pilot app runs from Phase 1 (question 24). The MVP needs exit criteria.

## Decision Drivers

* A real internal app with three to five features, one workflow and one calculation
* Not business-critical
* Exit criteria that test the core promises

## Considered Options

* Back office of a consumer-electronics web shop
* The portfolio management app (suggested candidate if still active)

## Decision Outcome

Chosen option: "Back office of a consumer-electronics web shop". Proposed features: catalogue, inventory, orders, customers, returns; the storefront comes later. Agreed exit criteria: (1) a BA adds a feature without a developer; (2) a developer adds a calculation without touching the platform; (3) running behaviour traces to a commit.

### Consequences

* Good, because exit criteria test the core promises: BA autonomy, extension isolation, traceability
* Bad, because the feature list is still proposed, not final

## Pros and Cons of the Options

### Back office of a consumer-electronics web shop

* Good, because it is a real back office with workflows and calculations

### The portfolio management app (suggested candidate if still active)

* Good, because its existing specs make it a strong candidate
* Bad, because only viable if the app is still active

## More Information

* Source: design plan decision D20, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 0.
* Scale targets (ADR-0019) are set with this pilot.
* CI and the `Requested-by:` trailer check (`.github/workflows/ci.yml`, add-ci-and-governance) enforce criterion 3's audit trail: every pull request is checked, and every agent commit names who asked for it.
