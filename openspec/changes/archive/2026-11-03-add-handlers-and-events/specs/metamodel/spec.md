# Spec Delta

## MODIFIED Requirements

### Requirement: Contracts, computed fields and rules in the metamodel
The metamodel SHALL hold, per feature, its contracts in declaration order (qualified name, kind, input entity, output
type, event, reads). Per field it SHALL hold the computing contract and the stored flag, and per entity and command the
rule contracts in declaration order. A computed field MUST be read-only and not required. A computed field that is not
stored MUST NOT be the entity's display field.

#### Scenario: Pilot contracts built
- **GIVEN** the pilot model
- **WHEN** the metamodel is built
- **THEN** feature `catalogue` holds contracts `Catalogue.IsPremium`, `Catalogue.PremiumNeedsWarranty`, `Catalogue.ApplyPriceChange` (command handler) and `Catalogue.RecordPriceChange` (event handler) in that order, Product's `premium` is computed by `Catalogue.IsPremium` and stored, and Product has rules `Catalogue.PremiumNeedsWarranty`

#### Scenario: Display field skips a field that is not stored
- **GIVEN** an entity whose first string field is `label: { type: string, computed: ProductLabel }` and whose next string field is `sku`
- **WHEN** the metamodel is built
- **THEN** the entity's display field is `sku`

## ADDED Requirements

### Requirement: Handlers, events and subscribers in the metamodel
The metamodel SHALL hold per command its handler contract and emitted events in declaration order, per feature its
events (qualified name, fields with types) and subscribers (event, handler) in declaration order, and for each event
its subscribers across all features in model order.

#### Scenario: Pilot handler, event and subscriber built
- **GIVEN** the pilot model
- **WHEN** the metamodel is built
- **THEN** command `Catalogue.RepriceProduct` has handler `Catalogue.ApplyPriceChange` and emits `Catalogue.ProductRepriced`, and that event has fields sku, price, percent and the one subscriber `Catalogue.RecordPriceChange`
