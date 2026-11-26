# Proposal: add-declarative-rules-and-filters

Implementation order: independent of add-reference-snapshots, add-command-cascades and add-typed-handler-data. Where it goes in the vocabulary plan is the decision-maker's call. It changes the condition grammar, so the earlier it lands, the more later changes can use field comparisons.

## Why

In the ecommerce sample, two of the C# extensions have no logic in them:

| Class | What it does | C# lines | YAML lines (contract) |
| --- | --- | --- | --- |
| `Catalogue.VisibleProducts` (row filter) | Staff see every product; everyone else sees `status: Active` only | 5, plus the 1-line `Commerce.Staff` | 3 |
| `Catalogue.ValidStock` (rule) | `reserved` may not exceed `onHand` | 6 | 3 |

Neither has a loop, an algorithm or a lookup. They are C# for three reasons:
- **`rowFilter:` takes only a contract name.** The row-filter hook (add-conditions-audit-row-filter, ADR-0018) was built for the general case, a filter that may need code. The simple case, "this condition unless the caller is staff", never got a YAML form. ADR-0031 hit the same gap for ownership and solved it with `staff:`.
- **`rules:` takes only contract names.** ADR-0002 chose "structured conditions plus named C# rules" and put validation on the C# side. So even "this condition must hold, else this message" needs a contract and a class.
- **A condition cannot compare two fields.** A comparison's `value` is a literal or `{ param: name }`, so `reserved <= onHand` cannot be written at all.

Each of these costs a developer, a build and an extension load for something a business analyst could read and write.

## What Changes

- **A field operand in conditions.** A comparison may compare a field with another field of the same record: `{ field: reserved, op: le, value: { field: onHand } }`. Both sides must have comparable types. It works wherever conditions work: query `where`, `availableWhen`, `readonlyWhen`, `requiredWhen`, `visibleWhen`, and the two forms below. It is comparison only, with no arithmetic, so the ADR-0002 line holds ("expression strings are a DSL in disguise"). The server, the browser and SQL give the same result, checked by the shared condition cases.
- **Rules in YAML.** A `rules:` item may be a map instead of a contract name:
  ```yaml
  rules:
    - name: StockCovered
      require: { field: reserved, op: le, value: { field: onHand } }
      field: reserved
      message: Reserved stock cannot exceed stock on hand.
  ```
  It runs where a rule contract runs: entity rules, then command rules, after the field checks, in declaration order. A failure gives the same 422 error with code `rule`. The name keeps scenario expectations (`errors: [{ rule: StockCovered }]`) working. Contract names keep working beside it.
- **Row filters in YAML.** `rowFilter:` may be a map instead of a contract name:
  ```yaml
  Product:
    rowFilter: { where: { status: Active }, staff: [CatalogueManager, Warehouse, Support, Admin] }
  ```
  For callers without a staff role, the condition is ANDed into every compiled read of the entity, as a row filter is today. Staff roles and the job caller `System` see every record, as with ownership. The C# hook stays for filters that need code.
- **Sample.** The ecommerce sample drops `VisibleProducts`, `ValidStock` and `Commerce.Staff` from `Commerce.cs`, and their two contracts. `samples/backoffice` stays as it is: platform tests pin its `ProductsForRole` and `PremiumNeedsWarranty`. Fixture models test the new forms.

## Decisions relied on

- ADR-0037 (new): structured YAML rules and row filters, and the field operand. It amends ADR-0002.
- ADR-0002: the condition grammar and its null semantics. This change adds a value form, not an operator.
- ADR-0018: the row-filter hook and the read paths it applies to, unchanged.
- ADR-0023: when rules run around standard and custom commands, unchanged.
- ADR-0031: `staff:` roles and the `System` bypass, reused for YAML row filters.
- ADR-0011: the editor schemas are the validator's schemas. `rules` items and `rowFilter` become `oneOf` string or map.

## Models touched

- Application model: the condition `value` form `{ field: <path> }`, map items in entity and command `rules`, and the map form of entity `rowFilter`.
- UI model and infrastructure model: none. Browser-evaluated conditions (`availableWhen`, `visibleWhen`, `readonlyWhen`, `requiredWhen`) accept the field operand.
