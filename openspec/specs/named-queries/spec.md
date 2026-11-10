# named-queries Specification

## Purpose
Lets a feature declare named, read-only queries in YAML (source entity, selected fields including reference
paths, a structured condition and a sort order), validated at load and served as paged JSON.

## Requirements

### Requirement: Query declaration
A feature's application file MAY declare `queries:`, a map from a PascalCase name to a query with `from` (an
entity, unqualified or `<Feature>.<Entity>`), `select` (a non-empty list of paths), and optionally `where` and
`orderBy`. Any other key, including `params` and `sql`, MUST be a schema error listing the allowed keys.

#### Scenario: Sample queries load
- **GIVEN** the pilot model with queries `AllProducts` and `ActiveProducts` from `Product`
- **WHEN** the model is loaded
- **THEN** loading succeeds

#### Scenario: Parameters not supported yet
- **GIVEN** a query that declares `params: { minPrice: decimal }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `params` listing the allowed keys from, select, where and orderBy

#### Scenario: Unknown source entity
- **GIVEN** a query with `from: Prodcut`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Prodcut` asking "did you mean 'Product'?"

### Requirement: Names unique across element kinds
Within a feature, entity and query names MUST be unique together (ADR-0015). A query with the name of an entity
of the same feature MUST be an error at the query name.

#### Scenario: Query named like an entity
- **GIVEN** an entity `Product` and a query `Product` in the same feature
- **WHEN** the model is loaded
- **THEN** loading fails with an error at the query name saying `Product` is already an entity in this feature

### Requirement: Field paths
A path SHALL be a field of the `from` entity, or a reference field followed by `.` and a path in the referenced
entity, to any depth, and MAY end with a value field followed by `.` and one of its parts. Every path in `select`,
`where` and `orderBy` MUST resolve at load; an unresolved segment MUST be an error at the path naming the entity or
value object searched, with a did-you-mean hint.

#### Scenario: Misspelt segment
- **GIVEN** a query from `Product` selecting `brand.nme`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `brand.nme` saying `Brand` has no field `nme` and asking "did you mean 'name'?"

#### Scenario: Path through a non-reference field
- **GIVEN** a query from `Product` selecting `price.amount`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `price.amount` saying `price` is not a reference

#### Scenario: Two-level path
- **GIVEN** a query from `Product` selecting `category.parent.name`
- **WHEN** the model is loaded
- **THEN** loading succeeds

#### Scenario: Value object part
- **GIVEN** a query from `Customer` selecting `billing.city`, and a query selecting `billing.town`
- **WHEN** the model is loaded
- **THEN** the first resolves; the second fails at `billing.town` saying `Address` has no field `town` and asking "did you mean 'city'?"

### Requirement: Query conditions
`where` SHALL use the ADR-0002 condition forms and operators, with paths as field names. Values MUST be checked
at load against the field type: enum values against the declared values, numbers for numeric fields, text for
string fields, and `isNull` for reference paths that end in a reference field. A `{ param: ... }` value MUST be an
error saying parameters are not supported yet.

#### Scenario: Unknown enum value
- **GIVEN** `where: { status: Activ }` in a query from `Product`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Activ` listing the values Draft, Active and Discontinued

#### Scenario: Condition on a reference path
- **GIVEN** `where: { field: brand.name, op: startsWith, value: Lum }`
- **WHEN** the query is run
- **THEN** only products whose brand name starts with `Lum`, ignoring ASCII case, are returned

#### Scenario: Parameter value
- **GIVEN** `where: { field: price, op: ge, value: { param: minPrice } }`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `param` saying query parameters are not supported yet

### Requirement: Query sort order
Each `orderBy` item SHALL be a path (ascending) or `{ field: <path>, dir: asc | desc }`. Rows MUST be ordered by
the items in order, then by the root entity's `id` ascending as a tie-break. A query without `orderBy` MUST be
ordered by `id`.

#### Scenario: Products by name
- **GIVEN** `AllProducts` with `orderBy: [name]` and products `Gamma`, `Alpha`, `Beta`
- **WHEN** the query is run
- **THEN** the rows come back as `Alpha`, `Beta`, `Gamma`

#### Scenario: Descending item
- **GIVEN** `orderBy: [{ field: price, dir: desc }]`
- **WHEN** the query is run
- **THEN** the most expensive product comes first

### Requirement: Query endpoint
`GET /api/query/{feature}/{Query}` SHALL run the named query and return `{ items, total, page, size }`. Each item
MUST hold the root `id` and one key per `select` path, named by the path text. A path that passes through an
unset reference MUST be `null`. An unknown feature or query MUST return 404 naming it.

#### Scenario: Active products
- **GIVEN** products `Beta` (Active, brand `Lumina`), `Alpha` (Draft) and `Gamma` (Active, brand `Sonora`)
- **WHEN** a client sends `GET /api/query/catalogue/ActiveProducts`
- **THEN** the items are `Beta` then `Gamma`, `total` is 2, and the first item has `"brand.name": "Lumina"` and its `id`

#### Scenario: Unset reference on a path
- **GIVEN** a category `Televisions` without parent and a product in it
- **WHEN** a query selecting `category.parent.name` is run
- **THEN** that product's `category.parent.name` is `null`

#### Scenario: Unknown query
- **WHEN** a client sends `GET /api/query/catalogue/CheapProducts`
- **THEN** the response is 404 with an error naming `catalogue/CheapProducts`

### Requirement: Query paging, sort and values
The query endpoint SHALL accept `page`, `size`, `sort` and `dir` with the defaults and limits of the entity list.
`sort` MUST be one of the query's `select` paths and replaces `orderBy`; `id` stays the tie-break. Values MUST
use the data API's JSON formats; a selected reference field is `{ id, display }`.

#### Scenario: Sort by a selected path
- **WHEN** a client sends `GET /api/query/catalogue/AllProducts?sort=brand.name&dir=desc`
- **THEN** the items are ordered by brand name descending, then by id

#### Scenario: Sort by a path not selected
- **WHEN** a client sends `GET /api/query/catalogue/AllProducts?sort=warrantyMonths`
- **THEN** the response is 400 with an error on `sort` listing the selectable paths

#### Scenario: Decimal in a query row
- **GIVEN** a product priced 1299
- **WHEN** `AllProducts` is requested
- **THEN** its `price` is the JSON string `"1299.00"`
