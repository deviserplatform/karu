# Spec Delta: row-filters

## ADDED Requirements

### Requirement: Row filters written in YAML
An entity MAY declare `rowFilter: { where, staff }` instead of a contract name. `where` is an ADR-0002 condition on the entity's fields and reference paths, without parameters (KARU909 otherwise), and `staff` an optional list of declared roles (KARU909 otherwise). A child entity MUST NOT have one (KARU909).

#### Scenario: Visible products
- **GIVEN** `rowFilter: { where: { status: Active }, staff: [CatalogueManager, Admin] }` on Product
- **WHEN** the metamodel is built
- **THEN** Product's row filter is that condition with those staff roles, and no contract

#### Scenario: Unknown staff role
- **GIVEN** `staff: [Manger]` in a model whose roles are Manager and Admin
- **WHEN** the model is loaded
- **THEN** loading fails with KARU909 at `Manger`, suggesting `Manager`

### Requirement: YAML row filters on reads and writes
For a caller without a staff role, a YAML row filter's condition SHALL be ANDed into every read path and write check a row-filter contract's result is, in the same place in the query and with the ownership condition. Staff roles and the platform caller `System` MUST see every record. No extension SHALL be invoked.

#### Scenario: Customer sees active products only
- **GIVEN** one Draft and two Active products and the filter above
- **WHEN** a Customer lists Product, looks it up and reads the Draft product by id
- **THEN** the list and the lookup hold the two Active products with `total` 2, and the read by id is 404

#### Scenario: Staff sees every product
- **WHEN** a CatalogueManager lists Product
- **THEN** all three products are returned

#### Scenario: Same rows on every provider
- **WHEN** the scenarios above run on SQLite and on PostgreSQL
- **THEN** the items and totals are equal
