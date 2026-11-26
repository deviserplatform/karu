---
status: proposed
date: 2026-11-26
decision-makers: Karthick
---

# Rules and row filters in YAML, and comparisons between fields

## Context and Problem Statement

ADR-0002 chose structured conditions for guards and filters, and named C# rules for "anything more". ADR-0018 then made the row filter a C# contract. Both hooks take only a contract name. So a check with no logic in it still needs a contract, a C# class, a build and an extension load. In the ecommerce sample:
- `VisibleProducts` returns `status: Active` unless the caller is staff.
- `ValidStock` checks `reserved <= onHand`.

The second cannot be written as a condition at all, because a comparison's value is a literal or a query parameter, never another field. ADR-0031 hit the same gap for ownership and solved it with a keyword. Should simple rules and row filters be YAML, and may a condition compare two fields?

## Decision Drivers

* Business analysts write and read simple checks without a developer (ADR-0002, answer 4)
* Configuration only (design principle 1): conditions and role lists, no arithmetic, no loops
* One condition semantics in the server, the browser and SQL
* The C# hooks keep working for checks that need code

## Considered Options

* Structured YAML forms: a field operand, rule maps and row-filter maps
* Keep the C# contracts only
* Expression strings (`reserved <= onHand`)

## Decision Outcome

Chosen option: "Structured YAML forms".

* A comparison may take `value: { field: <path> }` with `eq`, `ne`, `lt`, `le`, `gt` or `ge`, between fields of comparable types. It is false when either side is empty, as ADR-0002's null rule says.
* A `rules:` item may be `{ name, require, field, message }`: the rule fails when `require` does not hold, with the same error body as a rule contract.
* `rowFilter:` may be `{ where, staff }`: the condition is ANDed into every read of the entity for callers without a staff role. Staff and the platform caller `System` see every record, as with ownership.
* Contract names keep working in both places, for checks that need lookups, arithmetic or code.

This amends ADR-0002: a comparison is "field, operator, value or field". Built in change add-declarative-rules-and-filters.

### Consequences

* Good, because the simplest rules and filters need no extension, so a model without code can still validate and filter.
* Good, because one grammar still serves queries, guards, visibility, rules and filters, and all of it translates to SQL.
* Bad, because the three condition evaluators and the shared case file grow by one value form.
* Bad, because there are now two ways to write a rule or a row filter. The guide shows the YAML form first and the C# form for what it cannot express.

## Pros and Cons of the Options

### Keep the C# contracts only

* Good, because nothing changes.
* Bad, because a one-line condition costs a contract, a class, a build and a developer.

### Expression strings

* Good, because `reserved <= onHand` is short.
* Bad, because expression strings are a DSL in disguise (ADR-0002): they invite arithmetic and functions, need a parser, and lose the schema checks in the editor.

## More Information

* Design: [openspec/changes/add-declarative-rules-and-filters/design.md](../../openspec/changes/add-declarative-rules-and-filters/design.md).
* Related: [ADR-0002](0002-structured-conditions.md) (amended), [ADR-0018](0018-cross-cutting-scope.md) (the row-filter hook), [ADR-0031](0031-record-ownership.md) (`staff` and `System`).
