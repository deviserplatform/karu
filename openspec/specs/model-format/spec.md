# model-format Specification

## Purpose
One canonical style for model files and the `karu fmt` command that writes it: flow style for small maps and lists, comments kept, and a safety check that the formatted model loads to the same metamodel, UI and schema snapshot.

## Requirements

### Requirement: Model style
`karu fmt` SHALL write a map or list in flow style when its values are scalars or lists of scalars, no comment is attached to or inside it, its line fits in 120 characters, and it is not a structural section; otherwise it SHALL write it in block style. Condition trees with `all`, `any` or `not` SHALL be block style.

#### Scenario: A field on one line
- **GIVEN** a field written as a block with `type: string`, `max: 300` and `unique: true`
- **WHEN** `karu fmt` runs
- **THEN** the field is written as `owner: { type: string, max: 300, unique: true }`

#### Scenario: A commented field stays a block
- **GIVEN** a field block with a comment on its `max` line
- **WHEN** `karu fmt` runs
- **THEN** the field stays in block style and the comment stays on the `max` line

### Requirement: Short fields and quoting
In application files, `karu fmt` SHALL write a field that has only `type`, `ref` or `value`, optionally with `required`, in the short form (`T` when required, `T?` otherwise). It SHALL quote a scalar only when YAML 1.2 core needs it.

#### Scenario: Short reference
- **WHEN** `customer: { ref: Customers.Customer, required: true }` is formatted
- **THEN** it is written as `customer: Customers.Customer`

#### Scenario: Unneeded quotes
- **WHEN** `'on': Cart` is formatted
- **THEN** it is written as `on: Cart`

### Requirement: Safe and stable formatting
`karu fmt` MUST keep every comment and the order of keys. It MUST write nothing when the formatted model loads with different diagnostics, metamodel, UI model or migration snapshot, and it MUST report the first file that differs. Formatting a formatted folder MUST change nothing.

#### Scenario: Formatting twice
- **GIVEN** the ecommerce sample after `karu fmt`
- **WHEN** `karu fmt` runs again
- **THEN** no file changes

#### Scenario: A model that does not load
- **GIVEN** a model with a schema error
- **WHEN** `karu fmt` runs
- **THEN** no file is written and the error is reported

### Requirement: Format check
`karu fmt --check <folder>` SHALL write nothing, list the files that would change, and exit with code 1 when at least one would change, 0 otherwise.

#### Scenario: Unformatted file in CI
- **GIVEN** an application with one file in block style that the rule writes in flow style
- **WHEN** `karu fmt --check .` runs
- **THEN** it lists that file and exits with code 1
