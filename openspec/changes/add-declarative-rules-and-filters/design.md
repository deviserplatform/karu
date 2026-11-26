# Design: add-declarative-rules-and-filters

## Context

- Conditions: `ConditionDef` (`src/Karu.Metamodel/ConditionDef.cs`) holds `CondCompare(Path, Op, Value)`, where `Value` is a typed literal or a `ParamRef`. Three evaluators share one semantics (ADR-0002, field-conditions "One condition semantics"): `ConditionEvaluator` in C#, `QueryResolver.Compare` in SQL, and `web/src/app/core/conditions.ts` in the browser. `tests/shared/condition-cases.json` keeps them equal.
- Rules: `rules:` on an entity or a command lists rule contracts (KARU904). `RecordRules.Check` (`src/Karu.Data/Records/RecordRules.cs`) invokes each through the extension invoker. `SavePipeline` and `AggregateWriter` call it after the field checks and calculations.
- Row filters: `rowFilter: <Contract>` on an entity (KARU909). `RowFilterSource.For(entity, caller)` (`src/Karu.Data/RowFilters/RowFilterSource.cs`) ANDs the ownership condition (`Ownership.For`) with the contract's result, and every compiled read uses it.

## Goals / Non-Goals

**Goals:** let a business analyst write a field-to-field comparison, a validation rule and a role-dependent row filter in YAML, with the same semantics, error bodies and read paths as the C# forms.

**Non-Goals:** arithmetic or functions in conditions (`onHand - reserved >= quantity` stays C#); conditions on the caller beyond staff roles (ownership covers the user); a field operand across records (only paths of the same record, including reference paths where conditions already allow them); the SDK `Condition` builder gaining a field operand (C# filters can compare in code); changing `samples/backoffice`.

## Decisions

### D1. The field operand

- YAML: `value: { field: <path> }`, a third `value` form beside a literal and `{ param: name }`. In the schema, the `compare` definition's `value` becomes `oneOf` scalar, `param` and a new `fieldRef` definition (`{ field: path }`, required, no other keys). The shorthand `{ reserved: { le: { field: onHand } } }` follows from the same value forms, if the shorthand operator form already takes `param`.
- Operators: `eq`, `ne`, `lt`, `le`, `gt`, `ge` only. `contains`, `startsWith`, `in` and `isNull` with a field operand are a load error, because the case-folding and list rules of ADR-0002 are defined against literals.
- Types: both paths must exist, be stored (not computed-only), and have comparable types: int with int, decimal with int or decimal, date with date, datetime with datetime, string with string, bool with bool, and enum with an enum of the same values. A reference compares only with a reference to the same entity (ids). Anything else is KARU339 at the operand, naming both types.
- Nulls (ADR-0002): a comparison with a field operand is false when either side is missing, so `ne` and `not` never match an empty field on either side. This rule is added to the shared case file.
- Metamodel: `FieldRef(string Path)` beside `ParamRef`, held in `CondCompare.Value`. `ConditionEvaluator.Compare` reads the second value through the same `valueOf`. `QueryResolver.Compare` emits a column-to-column comparison (SqlKata `WhereColumns`, joining reference paths as for the left side). `ParamPruning` and `UserFilters` leave a `FieldRef` comparison alone. The browser evaluator reads both paths with `valueOf`.
- Parity: `tests/shared/condition-cases.json` gains field-operand cases (each type pair, nulls on either side, a reference path), run by the existing C#, SQLite, PostgreSQL and browser parity tests.

### D2. Rules in YAML

- Shape: a `rules:` item is a contract name (as today) or a map `{ name, require, field?, message }`.
  - `name`: PascalCase and unique among the entity's or command's rules and the feature's contracts (KARU904). It identifies the rule in error provenance and in scenario `errors: [{ rule: <name> }]`. The qualified name is `<Feature>.<name>`, like a contract.
  - `require`: an ADR-0002 condition over the record's fields (the proposed record after calculations, as a rule contract sees it). The rule fails when the condition does not hold, including when it is false because of a missing value.
  - `field`: optional. The field the error is reported on. Without it the error is record-level (field null).
  - `message`: required, the error message as written.
- Schema: `rules.items` becomes `oneOf` the current name pattern and a `rule` definition with those four keys. KARU904 gets new messages for a duplicate name, a name that is also a contract, and an unknown `field`.
- Metamodel: a rule reference becomes either a contract name or a `RuleDef(Name, Condition, Field, Message)`. The entity's and command's rule lists keep their order, with both kinds mixed.
- Runtime: `RecordRules.Check` evaluates a `RuleDef` with `ConditionEvaluator.Holds` over the same `EntityRecord` the contract rules get (`RecordCalculations.ForRules`), in list order, collecting errors with code `rule`. An entity whose rules are all YAML needs no extension invoker.
- Children: a YAML rule on a child entity runs where its contract rules run today (`AggregateWriter`), over the child item.
- Scenarios: `errors: [{ rule: StockCovered }]` matches a YAML rule by its name, as it matches a contract (ScenarioRuleProvenanceTests' rules apply unchanged).

### D3. Row filters in YAML

- Shape: `rowFilter:` is a contract name (as today) or a map `{ where, staff? }`.
  - `where`: an ADR-0002 condition over the entity's fields and reference paths, checked like a query `where` (field paths, value types, KARU339 for field operands). `{ param: ... }` is not allowed (a row filter has no request parameters; KARU909).
  - `staff`: optional role list (declared roles, KARU909 for an unknown role). Callers with one of these roles, and the platform caller `System` (jobs), see every record. As with ownership, platform-run completions and subscriber writes are not filtered (row-filters "Hidden records on writes").
- Runtime: `RowFilterSource.For` returns the ownership condition ANDed with the YAML condition, unless the caller is staff or `System`. No contract is invoked, so no extension invoker is needed and the "Row filter failures" requirement cannot be triggered by a YAML filter: its condition is checked at load.
- KARU908 (a rowFilter contract no entity names) is unchanged. A YAML row filter declares no contract.

### D4. What does not change

- The generator and the SDK: a YAML rule or row filter has no contract, so no typed base class is generated and `ExtensionLoader` matches nothing for it. A model with a rule contract and a YAML rule of the same name is KARU904, so names never clash with classes.
- The UI model: no new keyword. Conditions evaluated in the browser (`availableWhen`, `visibleWhen`, `readonlyWhen`, `requiredWhen`) accept the field operand through D1. The UI metadata carries the operand as `{ "field": "<path>" }` in the condition JSON.
- Migrations: none. The schema snapshot does not include conditions, rules or row filters.
- Codes: KARU339 is new (the field operand). The rule and row-filter shape problems reuse KARU904 and KARU909 with new messages.

### D5. Open questions (please review)

- The rule key: `require` reads as "this must hold". `check` or `when` were considered. `when` reads the wrong way round (as the failure condition), and `check` is vaguer.
- `staff` on a YAML row filter repeats ownership's `staff` when an entity has both. Option: let a YAML row filter without `staff` take the entity's `ownership.staff`. The proposal keeps them separate, because they can differ (Warehouse may see every product but not every order).
- Whether a YAML rule may also be declared once per feature (`rules:` at the top level, named and reused by several entities). The proposal keeps rules inline on the entity or command, because the sample has no reuse.
