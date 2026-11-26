---
status: proposed
date: 2026-11-26
decision-makers: Karthick
---

# Row filters in YAML

## Context and Problem Statement

ADR-0018 made the row filter a C# contract, and `rowFilter:` takes only a contract name. So a filter with no logic in it still needs a contract, a C# class, a build and an extension load. In the ecommerce sample, `VisibleProducts` returns `status: Active` unless the caller is staff. ADR-0031 hit the same gap for ownership and solved it with `{ field, staff }`.

The same sample has a rule with no logic, `ValidStock` (`reserved <= onHand`). It cannot be written as a condition, because a comparison's value is a literal or a query parameter, never another field.

Should simple row filters, and simple rules, be YAML?

## Decision Drivers

* Configuration only (design principle 1): conditions and role lists, no arithmetic, no loops
* A row filter is a security boundary: it should be reviewable and should not fail at run time
* One condition semantics in the server, the browser and SQL, kept equal by the shared cases
* One clear way to write each kind of check
* The C# hooks keep working for checks that need code

## Considered Options

* A YAML row filter only (`rowFilter: { where, staff }`), with no change to the condition grammar
* A YAML row filter, YAML rules (`rules: [{ name, require, field, message }]`) and a field operand in conditions (`value: { field: <path> }`)
* Keep the C# contracts only

## Decision Outcome

Chosen option: "A YAML row filter only".

* `rowFilter:` may be `{ where, staff }`: the condition is ANDed into every read and write check of the entity for callers without a staff role. Staff and the platform caller `System` see every record, as with ownership.
* `where` is an ADR-0002 condition, without parameters. The condition grammar is unchanged.
* Contract names keep working, for filters that need code.
* Rules stay C# contracts, and conditions do not compare fields. Revisit when real models show many rules that are a single comparison.

Built in change add-yaml-row-filters.

### Consequences

* Good, because who sees which records is in the model next to ownership, where a reviewer reads it.
* Good, because a YAML filter is checked at load and cannot throw, so the fail-closed 500 of a filter contract cannot happen.
* Good, because the three condition evaluators and the shared case file do not change.
* Bad, because there are two ways to write a row filter. The guide shows the YAML form first and the contract for filters that need code.
* Bad, because a one-comparison rule such as `ValidStock` still needs a C# class.

## Pros and Cons of the Options

### YAML row filter, YAML rules and a field operand

* Good, because the simplest rules and filters need no extension at all.
* Bad, because a field operand is the first step from "field, operator, literal" towards expressions. Arithmetic and functions would be the next requests, which ADR-0002 rejected as a DSL in disguise.
* Bad, because every new value form must behave the same in C#, in SQL on each provider and in the browser.
* Bad, because there would be two ways to write a rule, and YAML rules are tested only through scenarios, not unit tests.
* Bad, because the evidence is thin: the two samples have two rule contracts in all.

### Keep the C# contracts only

* Good, because nothing changes.
* Bad, because a one-line security filter costs a contract, a class, a build and a developer, and can fail at run time.

## More Information

* Design: [openspec/changes/add-yaml-row-filters/design.md](../../openspec/changes/add-yaml-row-filters/design.md).
* Related: [ADR-0002](0002-structured-conditions.md) (unchanged), [ADR-0018](0018-cross-cutting-scope.md) (the row-filter hook), [ADR-0031](0031-record-ownership.md) (`staff` and `System`).
* Lowering the cost of small C# rules (for example a typed one-line form generated from the model) is a possible later change.
