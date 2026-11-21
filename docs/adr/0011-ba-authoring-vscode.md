---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# BAs author in VS Code with JSON Schemas and Git for the MVP

## Context and Problem Statement

BAs and product people configure apps in YAML. They need an authoring tool for the MVP.

## Decision Drivers

* Nothing extra to build in an already large MVP
* Agents use the same files
* Autocomplete and inline errors

## Considered Options

* VS Code with JSON Schemas and Git
* A web editor

## Decision Outcome

Chosen option: "VS Code with JSON Schemas and Git". Schemas give autocomplete and inline errors, and agents use the same files.

The app repository ships `.vscode/settings.json` (mapping `**/app.yaml`, `**/*.app.yaml` and `**/*.ui.yaml` to the platform schemas, YAML 1.2, SchemaStore off), `extensions.json` recommending `redhat.vscode-yaml`, and a `validate` task whose problem matcher puts validator errors in the Problems panel. The same schema files drive the editor and the CLI. They use only keywords both validators enforce: draft-07 without `const`, `if/then/else`, `propertyNames` or `dependencies`, guarded by a test.

### Consequences

* Good, because nothing extra to build
* Good, because humans and agents share one workflow
* Bad, because BAs need basic Git; a preconfigured workspace and the Git host's web editor ease that
* Bad, because reference and layer errors appear only after running the validate task, not while typing, until a Karu language server exists

## Pros and Cons of the Options

### VS Code with JSON Schemas and Git

* Good, because nothing to build
* Bad, because BAs need Git skills

### A web editor

* Bad, because it is a product of its own (concurrency, Git integration, permissions), a large addition to the MVP

## More Information

* Source: design plan decision D11, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 0.
* Revisit after the pilot (ADR-0020).
* Amended 2026-10-29 with the Phase 0 spike findings: [spikes/yaml-validator/FINDINGS.md](../../spikes/yaml-validator/FINDINGS.md). The final verdict is still pending the manual check in [spikes/yaml-validator/VSCODE-CHECK.md](../../spikes/yaml-validator/VSCODE-CHECK.md) (inline errors, completion and the Problems panel were not seen in VS Code).
* Amended 2026-11-20 (change add-ci-and-governance): the app repository kit ships in `samples/backoffice` (`.vscode/settings.json` with all nine schema mappings, `extensions.json`, the `Karu: validate model` task, `AGENTS.md` and `CODEOWNERS.example`) and tests pin it. The manual VS Code check ([spikes/yaml-validator/VSCODE-CHECK.md](../../spikes/yaml-validator/VSCODE-CHECK.md)) is still pending.
