## MODIFIED Requirements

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
- **THEN** loading fails with KARU313 at `renamedFrom`, saying it cannot be used on command inputs

#### Scenario: Entity rename hint not supported
- **GIVEN** an entity declaring `renamedFrom: Item` beside its `fields`, while business-table rename generation is unsupported
- **WHEN** the model is loaded and a migration is requested against an old Item table snapshot
- **THEN** the registry hint loads, but the generator still refuses the removed/table-renamed entity and writes no migration

## ADDED Requirements

### Requirement: Registry-only rename hints
An entity or approval definition SHALL accept renamedFrom naming its old same-feature PascalCase name, or a qualified old feature/name for registry identity only. It MUST NOT name itself, another current declaration, or an old name claimed by another declaration of that registry kind. The hint MUST NOT rename business tables, change storage-name derivation or make unsupported entity migrations legal.

#### Scenario: Approval rename loads
- **GIVEN** ProductApproval declares renamedFrom ItemApproval and ItemApproval is not declared
- **WHEN** the model loads
- **THEN** it retains the resolved old qualified registry name without changing any business storage name

#### Scenario: Ambiguous hints rejected
- **GIVEN** two approval definitions claim the same old qualified name, or a hint claims another current definition
- **WHEN** the model loads
- **THEN** it reports a positioned error at the conflicting hint

#### Scenario: Registry hint does not affect application drift
- **GIVEN** a model with compatible business tables and only a registry hint added or removed
- **WHEN** its application snapshot is compared
- **THEN** the hint alone produces no application schema drift or generated DDL
