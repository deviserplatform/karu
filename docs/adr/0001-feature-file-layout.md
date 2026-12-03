---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# One YAML file per layer per feature

## Context and Problem Statement

An application is a Git folder of small YAML files grouped by feature. Answer 18 asks for one file per feature; Req 3 asks for separate layer models (application, UI, infrastructure). We need a layout that satisfies both.

## Decision Drivers

* Req 3: the application, UI and infrastructure models are separate
* Validator, CODEOWNERS and diffs should work per layer
* BAs and designers should rarely edit the same file (fewer merge conflicts)
* Files should stay small and readable

## Considered Options

* A. One file per layer, per feature (`features/orders/orders.app.yaml`, `orders.ui.yaml`)
* B. One file per feature with layer sections (`features/orders.yaml` with `app:` and `ui:`)

## Decision Outcome

Chosen option: "A. One file per layer, per feature", because per-layer files let the validator, CODEOWNERS and diffs work per layer, as Req 3 requires. With ADR-0007 (computed default UI) most features need no UI file at all. Cross-cutting infrastructure lives in `infra/`, split by concern (`datasources.yaml`, `identity.yaml`, `connectors.yaml`, `jobs.yaml`). The manifest `app.yaml` lists the features (`features: [orders, catalogue]`). Each feature is a lowercase folder `features/<name>/` holding at most `<name>.app.yaml` and `<name>.ui.yaml`; other YAML files there are reported (test scenario files, `<name>.scenarios.yaml`, join with the ADR-0017 runner). The feature's qualifier in references is its folder name in PascalCase (`orders` → `Orders`). The validator rejects any reference from an application file to a UI element.

### Consequences

* Good, because layers are cleanly separated and the validator can enforce layer rules per file
* Good, because ownership maps to files (BAs own `features/`, designers own `themes/`)
* Good, because BAs and designers rarely edit the same file
* Bad, because there are more files than with one file per feature

## Pros and Cons of the Options

### A. One file per layer, per feature (`features/orders/orders.app.yaml`, `orders.ui.yaml`)

* Good, because layer separation is physical, not just a section
* Good, because review, ownership and merges stay within one layer
* Bad, because a feature spans more files

### B. One file per feature with layer sections (`features/orders.yaml` with `app:` and `ui:`)

* Good, because it has the fewest files
* Bad, because layers are separated only by section
* Bad, because every review and merge crosses layers, causing more conflicts

## More Information

* Source: design plan decision D1, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 0.
* Related: ADR-0007 (default UI), ADR-0009 (domain concepts inside the application model).
* Amended 2026-10-29 with the Phase 0 spike findings: [spikes/yaml-validator/FINDINGS.md](../../spikes/yaml-validator/FINDINGS.md).
* Amended 2026-12-03 with change add-storage-mapping (proposed, ADR-0042): `infra/storage/<feature>.yaml` is the first per-feature infrastructure file. It is named after a feature listed in `app.yaml` and maps that feature's entities to existing tables; the application file never refers to it.
