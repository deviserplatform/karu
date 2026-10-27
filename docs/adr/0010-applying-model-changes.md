---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# Hot reload in development; restart with migrations in production

## Context and Problem Statement

The runtime interprets YAML, so model changes could be applied live. In production, model, schema and extensions must change together under one commit.

## Decision Drivers

* Fast feedback for BAs and agents
* Model, schema and extensions consistent under one commit
* The commit stamp must stay true

## Considered Options

* Hot reload in development; restart with migrations in production
* Hot reload everywhere

## Decision Outcome

Chosen option: "Hot reload in development; restart with migrations in production". Seeing a YAML change in seconds is the main payoff of runtime interpretation; in production a restart guarantees consistency and keeps the commit stamp true.

### Consequences

* Good, because seconds-level feedback in development
* Good, because production always runs one consistent commit
* Bad, because production model changes require a restart

## Pros and Cons of the Options

### Hot reload in development; restart with migrations in production

* Good, because fast dev feedback and consistent production

### Hot reload everywhere

* Bad, because in-flight requests run on an old model
* Bad, because schema changes can be half-applied

## More Information

* Source: design plan decision D10, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 1.
