# Spec Delta

## MODIFIED Requirements

### Requirement: Record link
An item's `record` SHALL hold the linked entity's qualified name, the record's key as `id` in its entity's JSON id form
(a number for an integer key, a string otherwise) and `detailPage`, the entity's detail page when the caller may read
the entity now, otherwise null. An item without a link, or whose entity the model no longer has, SHALL carry
`record: null` or a null `detailPage`.

#### Scenario: Reader without permission
- **GIVEN** a notification linked to Catalogue.Product 7 for a user who lost read permission on Product
- **WHEN** the user lists notifications
- **THEN** the item keeps its text and has `detailPage: null`

#### Scenario: Link to a string-keyed record
- **GIVEN** a notification linked to territory `EU/WEST`
- **WHEN** its recipient lists notifications
- **THEN** the item's `record.id` is the JSON string `"EU/WEST"`

#### Scenario: Entity removed from the model
- **GIVEN** a notification linked to a record of an entity the current model no longer has
- **WHEN** its recipient lists notifications
- **THEN** the item keeps its text, its `record.id` is the stored key text, and `detailPage` is null
