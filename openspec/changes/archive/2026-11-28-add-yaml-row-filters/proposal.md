# Proposal: add-yaml-row-filters

Implementation order: independent of add-reference-snapshots, add-command-cascades and add-typed-handler-data. Where it goes in the vocabulary plan is the decision-maker's call.

## Why

The ecommerce sample's `Catalogue.VisibleProducts` row filter has no logic in it. Staff see every product, and everyone else sees `status: Active` only:

| Class | C# lines | YAML lines (contract) |
| --- | --- | --- |
| `Catalogue.VisibleProducts` | 5, plus the 1-line `Commerce.Staff` | 3 |

It is C# only because `rowFilter:` takes nothing but a contract name. The row-filter hook (add-conditions-audit-row-filter, ADR-0018) was built for the general case, a filter that may need code, and the simple case "this condition unless the caller is staff" never got a YAML form. ADR-0031 hit the same gap for ownership and solved it with `{ field, staff }`.

A row filter is a security boundary, so the YAML form brings more than fewer lines:
- **Reviewable.** Who sees which records can be read in the model diff, next to ownership, instead of in a C# class.
- **No runtime failure.** A contract can throw, and the platform then fails closed with a 500 (row-filters "Row filter failures"). A YAML condition is checked when the model loads and cannot fail at run time.
- **No grammar change.** `where` uses the ADR-0002 conditions that query `where` already uses.

## What Changes

- **Row filters in YAML.** `rowFilter:` may be a map instead of a contract name:
  ```yaml
  Product:
    rowFilter: { where: { status: Active }, staff: [CatalogueManager, Warehouse, Support, Admin] }
  ```
  For callers without a staff role, the condition is ANDed into every compiled read and write check of the entity, where a contract's result goes today and together with ownership. Staff roles and the job caller `System` see every record, as with ownership. The C# hook stays for filters that need code.
- **Sample.** The ecommerce sample drops `VisibleProducts` and `Commerce.Staff` from `Commerce.cs`, and their contract. `samples/backoffice` stays as it is, because platform tests pin its `ProductsForRole`. Fixture models test the new form.

Not in this change (ADR-0037): conditions that compare two fields, and rules written in YAML. `Catalogue.ValidStock` stays a C# rule.

## Decisions relied on

- ADR-0037 (new): the YAML row filter, and why field comparisons and YAML rules are deferred.
- ADR-0002: the condition grammar and its null semantics, unchanged.
- ADR-0018: the row-filter hook and the read paths it applies to, unchanged.
- ADR-0031: `staff:` roles and the `System` bypass, reused.
- ADR-0011: the editor schemas are the validator's schemas. `rowFilter` becomes `oneOf` string or map.

## Result (recorded during apply, task 3.2)

Counted in the ecommerce sample, before and after group 3 (the YAML column counts the entity's `rowFilter` lines plus the contract's):

| | C# lines (`VisibleProducts` + `Commerce.Staff`) | YAML lines (`rowFilter` + contract) |
| --- | --- | --- |
| Before | 6 (5 + 1) | 4 (1 + 3) |
| After | 0 | 4 (the `rowFilter` block, no contract) |

The YAML stays at 4 lines, because `karu fmt` writes the map in block style. The 6 C# lines and the contract are gone.

Final counts, after rerunning `karu fmt .` on the sample at `e056ff5` (no files changed; `fmt --check` passes):

| | Before (`948792c`) | After (`e056ff5`) |
| --- | --- | --- |
| Product `rowFilter` block (YAML) | 1 | 4 |
| `VisibleProducts` contract (YAML) | 3 | 0 |
| `VisibleProducts` + `Commerce.Staff` (C#) | 6 | 0 |
| All sample YAML files | 1252 | 1252 |
| All sample C# files | 846 | 839 |
| `Commerce.cs` | 450 | 443 |

`Commerce.cs` drops 7 lines: the 6 counted above plus one blank separator.

## Models touched

- Application model: the map form of entity `rowFilter`.
- UI model and infrastructure model: none.
