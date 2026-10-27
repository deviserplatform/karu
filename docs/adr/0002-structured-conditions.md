---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# Structured conditions in YAML, named C# rules for anything more

## Context and Problem Statement

Guards, visibility conditions and cross-field checks need a way to be expressed. Design principle 1 keeps loops, branches and algorithms out of YAML, and the plan forbids a new DSL. BAs must still be able to express simple conditions such as "visible when status is Draft" without a developer.

## Decision Drivers

* YAML holds configuration only; no hidden DSL (answers 5 and 7)
* BAs configure simple conditions without a developer (answer 4)
* Conditions should translate to SQL and also run in the browser
* Reuse grammar that is needed anyway

## Considered Options

* Structured conditions (field, operator, value; all, any, not) plus named C# rules
* Named C# rules only
* Expression strings (CEL)
* JSONLogic

## Decision Outcome

Chosen option: "Structured conditions plus named C# rules", because the query `where` grammar (field, operator, value; all, any, not) is needed anyway, so reusing it for guards and visibility adds no new syntax. It translates to SQL and runs in the browser. Anything beyond it is a named C# rule.

### Consequences

* Good, because one condition grammar serves queries, guards, visibility and cross-field checks
* Good, because conditions run on the server, in SQL and in the browser
* Good, because BAs can write simple conditions themselves
* Bad, because anything beyond the fixed grammar needs a developer to write a C# rule
* Bad, because every new schema keyword must be reviewed so the grammar does not drift into a hidden DSL

## Pros and Cons of the Options

### Structured conditions (field, operator, value; all, any, not) plus named C# rules

* Good, because it adds no new syntax
* Good, because it is translatable to SQL and executable in the browser
* Bad, because expressiveness is deliberately limited

### Named C# rules only

* Good, because YAML stays minimal
* Bad, because BAs would need a developer for "visible when status is Draft", which breaks answer 4

### Expression strings (CEL)

* Bad, because expression strings are a DSL in disguise

### JSONLogic

* Bad, because its arithmetic and array operations invite logic into YAML

## More Information

* Source: design plan decision D2, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 0.
* Risk register: "YAML drifts into a hidden DSL" is mitigated by settling this early.
* Phase 0 spike: YAML schema and validator (D1, D2, D11).
