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

### Consequences

* Good, because nothing extra to build
* Good, because humans and agents share one workflow
* Bad, because BAs need basic Git; a preconfigured workspace and the Git host's web editor ease that

## Pros and Cons of the Options

### VS Code with JSON Schemas and Git

* Good, because nothing to build
* Bad, because BAs need Git skills

### A web editor

* Bad, because it is a product of its own (concurrency, Git integration, permissions), a large addition to the MVP

## More Information

* Source: design plan decision D11, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 0.
* Revisit after the pilot (ADR-0020).
