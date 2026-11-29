# Design: add-yaml-row-filters

## Context

- Row filters: `rowFilter: <Contract>` on an entity (KARU909). `RowFilterSource.For(entity, caller)` (`src/Karu.Data/RowFilters/RowFilterSource.cs`) ANDs the ownership condition (`Ownership.For`) with the contract's result, and every compiled read uses it.
- Ownership (ADR-0031): `ownership: { field, staff }`. Callers with a staff role and the platform caller `System` are not filtered.
- Conditions: `ConditionDef` (`src/Karu.Metamodel/ConditionDef.cs`), translated to SQL by `QueryResolver`, as for query `where`.

## Goals / Non-Goals

**Goals:** let a model write a role-dependent row filter in YAML, with the same read paths, write checks and responses as a row-filter contract.

**Non-Goals:** any change to the condition grammar (no field operand, no arithmetic); rules in YAML; conditions on the caller beyond staff roles (ownership covers the user); a YAML filter on a child entity; changing `samples/backoffice`.

## Decisions

### D1. Shape

- `rowFilter:` is a contract name (as today) or a map `{ where, staff? }`.
  - `where`: an ADR-0002 condition over the entity's fields and reference paths, checked like a query `where` (paths, value types). `{ param: ... }` is a load error (KARU909), because a row filter has no request parameters.
  - `staff`: optional list of declared roles (KARU909 for an unknown role, with a suggestion). Without it every caller except `System` is filtered.
- Schema: in `schemas/app.schema.json`, entity `rowFilter` becomes `oneOf` the contract-name pattern and a `rowFilterMap` definition (`where` required, `staff` optional, no other keys).
- A child entity may not have either form (KARU909, as today).

### D2. Runtime

- Metamodel: `EntityDef`'s row filter becomes either a contract name or a `RowFilterDef(Condition, Staff)`.
- `RowFilterSource.For` returns the ownership condition ANDed with the YAML condition, unless the caller has a staff role or is `System`. No contract is invoked, so an entity with a YAML filter needs no extension invoker, and the "Row filter failures" requirement cannot be triggered by it.
- Every place a contract's result is used today uses the YAML condition the same way: lists, lookups, reads by id (404), report queries and write checks. Platform-run completions and subscriber writes are not filtered, as today (row-filters "Hidden records on writes").

### D3. What does not change

- The generator and the SDK: a YAML filter declares no contract, so no typed base class is generated. KARU908 (a rowFilter contract no entity names) is unchanged.
- The UI model and the UI metadata: none.
- Migrations: none. The schema snapshot does not include row filters.
- Codes: no new code; the shape problems reuse KARU909 with new messages.

### D4. Open question (please review)

- `staff` on a YAML row filter repeats ownership's `staff` when an entity has both. Option: let a YAML row filter without `staff` take the entity's `ownership.staff`. The proposal keeps them separate, because they can differ (Warehouse may see every product but not every order), and an implicit default would hide who is filtered.
