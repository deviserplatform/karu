---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# Reference model elements by name, qualified as Feature.Element across features

## Context and Problem Statement

Model elements reference each other within and across features (question 19). References must survive renames safely.

## Decision Drivers

* Req 6: readable models
* Meaningful diffs
* Match how BAs talk
* Fail fast on broken references

## Considered Options

* By name, qualified as `Feature.Element` across features, with a CLI rename command
* By ID (GUIDs)

## Decision Outcome

Chosen option: "By name, qualified as `Feature.Element` across features". The validator resolves every reference at load, so a missed rename fails fast; a CLI `rename` command updates references and adds the `renamedFrom:` hint (ADR-0006).

Element and feature names are PascalCase; field names are camelCase. So `Catalogue.Customer` is a cross-feature reference, `customer.name` is a field path and `Order.status` is an entity field. An unqualified name resolves only inside its own feature. Names are unique within a feature across all element kinds (entity, query, event, command, contract, page).

### Consequences

* Good, because readable YAML and diffs
* Good, because broken references fail at load
* Bad, because renames touch every referencing file; the CLI command is needed to do this safely

## Pros and Cons of the Options

### By name, qualified as `Feature.Element` across features, with a CLI rename command

* Good, because readable and diff-friendly
* Bad, because renames ripple through files

### By ID (GUIDs)

* Bad, because GUIDs in YAML are unreadable and force people and agents to look them up

## More Information

* Source: design plan decision D15, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 1.
* Amended 2026-10-29 with the Phase 0 spike findings: [spikes/yaml-validator/FINDINGS.md](../../spikes/yaml-validator/FINDINGS.md) (resolution, did-you-mean hints and a qualify-it hint for cross-feature names all worked).
