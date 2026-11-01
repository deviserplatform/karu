# Spec Delta: model-loading

## ADDED Requirements

### Requirement: Rename hint on fields
A typed or reference field MAY declare `renamedFrom: <oldName>`, a camelCase field name, to tell the migration
generator that the field was renamed. The hint MUST NOT name the field itself, another field declared in the same
entity, or the platform fields `id` and `deletedAt`, two fields of one entity MUST NOT give the same old name, and
command inputs MUST NOT declare it. These errors use code KARU313. A valid hint is kept in the metamodel and
changes nothing else at runtime.

#### Scenario: Rename hint loads
- **GIVEN** Product declares `warrantyPeriod: { type: int, required: true, renamedFrom: warrantyMonths }` and no field `warrantyMonths`
- **WHEN** the model is loaded
- **THEN** loading succeeds and the metamodel field `warrantyPeriod` has the rename hint `warrantyMonths`

#### Scenario: Hint on a reference field
- **GIVEN** Product declares `maker: { ref: Brand, required: true, renamedFrom: brand }` and no field `brand`
- **WHEN** the model is loaded
- **THEN** loading succeeds

#### Scenario: Hint names a declared field
- **GIVEN** Product declares `name: { type: string }` and `title: { type: string, renamedFrom: name }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU313 at `name` in the `renamedFrom` value, saying `name` is still declared in Product

#### Scenario: Hint names the field itself
- **GIVEN** `sku: { type: string, renamedFrom: sku }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU313 at the `renamedFrom` value, saying a field cannot be renamed from itself

#### Scenario: Hint names a platform field
- **GIVEN** `removedOn: { type: datetime, renamedFrom: deletedAt }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU313 at the `renamedFrom` value, saying `deletedAt` is a platform field

#### Scenario: Two hints with the same old name
- **GIVEN** Product declares `a: { type: string, renamedFrom: old }` and `b: { type: string, renamedFrom: old }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU313 at the second `renamedFrom` value, naming field `a`

#### Scenario: Hint not camelCase
- **GIVEN** `title: { type: string, renamedFrom: Old_Name }`
- **WHEN** the model is loaded
- **THEN** loading fails with a schema error at the `renamedFrom` value

#### Scenario: Hint on a command input
- **GIVEN** a command input `reason: { type: string, renamedFrom: note }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU313 at `renamedFrom`, saying it applies to entity fields only

#### Scenario: Entity rename hint not supported
- **GIVEN** an entity declaring `renamedFrom: Item` beside its `fields`
- **WHEN** the model is loaded
- **THEN** loading fails with an unknown-key schema error at `renamedFrom`
