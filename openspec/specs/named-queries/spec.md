# named-queries Specification

## Purpose
Lets a feature declare named, read-only queries in YAML (source entity, selected fields including reference
paths, a structured condition and a sort order), validated at load and served as paged JSON.

## Requirements

### Requirement: Query declaration
A feature's application file MAY declare `queries:`, a map from a PascalCase name to a query with `from` (an
entity, unqualified or `<Feature>.<Entity>`), `select` (a non-empty list of paths), and optionally `where`, `orderBy`
and `params`; or a sql query with `sql` and its keys (sql-queries). Any other key MUST be a schema error listing the
allowed keys.

#### Scenario: Sample queries load
- **GIVEN** the pilot model with queries `AllProducts` and `ActiveProducts` from `Product`
- **WHEN** the model is loaded
- **THEN** loading succeeds

#### Scenario: Parameters not supported yet
- **GIVEN** a query that declares `params: { state: { type: enum } }`, a parameter type this change does not build
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `enum` listing the types string, int, decimal, bool, date and datetime

#### Scenario: Unknown query key
- **GIVEN** a query that declares `limit: 10`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `limit` listing the allowed keys from, select, where, orderBy, params, sql, columns, reads, unfiltered and maxRows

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
string fields, and `isNull` for reference paths that end in a reference field. A `{ param: <name> }` value MUST name
a declared parameter whose type fits the field and the operator (KARU325).

#### Scenario: Unknown enum value
- **GIVEN** `where: { status: Activ }` in a query from `Product`
- **WHEN** the model is loaded
- **THEN** loading fails with an error at `Activ` listing the values Draft, Active and Discontinued

#### Scenario: Condition on a reference path
- **GIVEN** `where: { field: brand.name, op: startsWith, value: Lum }`
- **WHEN** the query is run
- **THEN** only products whose brand name starts with `Lum`, ignoring ASCII case, are returned

#### Scenario: Parameter value
- **GIVEN** `params: { minPrice: { type: decimal } }` and `where: { field: price, op: in, value: { param: minPrice } }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU325 at `param` saying a parameter holds one value, so it cannot be the list of `in`; use eq

#### Scenario: Undeclared parameter
- **GIVEN** `params: { maxPrice: { type: decimal } }` and `where: { field: price, op: le, value: { param: maxPrise } }`
- **WHEN** the model is loaded
- **THEN** KARU325 at `maxPrise` says the query declares no parameter `maxPrise` and asks "did you mean 'maxPrice'?"

#### Scenario: Parameter of the wrong type
- **GIVEN** `params: { since: { type: date } }` and `where: { field: price, op: ge, value: { param: since } }`
- **WHEN** the model is loaded
- **THEN** KARU325 at `since` says `price` is of type decimal and the parameter `since` is of type date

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

### Requirement: Query parameters
Each `params` entry SHALL be keyed by a camelCase name and declare exactly one of `type` (`string`, `int`, `decimal`,
`bool`, `date`, `datetime`) and `ref` (an entity), and MAY declare `required: true`. Every declared parameter MUST be
used. A `ref` parameter MUST compare, with `eq` or `ne`, a reference field to that entity. An enum field MUST NOT be
compared with a parameter. Violations are KARU325.

#### Scenario: Reference parameter
- **GIVEN** `params: { brand: { ref: Brand, required: true } }` and `where: { field: brand, op: eq, value: { param: brand } }`
- **WHEN** the model is loaded
- **THEN** loading succeeds

#### Scenario: Reference parameter on another entity
- **GIVEN** `params: { brand: { ref: Category } }` and `where: { field: brand, op: eq, value: { param: brand } }`
- **WHEN** the model is loaded
- **THEN** KARU325 at `brand` says `brand` refers to `Catalogue.Brand` and the parameter to `Catalogue.Category`

#### Scenario: Both type and ref
- **GIVEN** `params: { brand: { type: int, ref: Brand } }`
- **WHEN** the model is loaded
- **THEN** KARU325 at `brand` says a parameter declares either type or ref

#### Scenario: Unused parameter
- **GIVEN** `params: { maxPrice: { type: decimal } }` and a `where` that does not use it
- **WHEN** the model is loaded
- **THEN** KARU325 at `maxPrice` says the query does not use the parameter

#### Scenario: Enum field
- **GIVEN** `params: { state: { type: string } }` and `where: { field: status, op: eq, value: { param: state } }`
- **WHEN** the model is loaded
- **THEN** KARU325 at `state` says enum fields take no parameter yet and suggests a view or a user filter

#### Scenario: Parameters elsewhere still refused
- **GIVEN** a view with `where: { field: price, op: ge, value: { param: minPrice } }`
- **WHEN** the model is loaded
- **THEN** KARU323 at `param` says views take no parameters

### Requirement: Parameters on the query and list endpoints
`GET /api/query/...` and `GET /api/list/...` SHALL take each parameter as `p.<name>=<value>` in the data API's text
form (ids for `ref`, `true`/`false`, `yyyy-MM-dd`, ISO 8601 date-times, invariant numbers); an empty value counts as
absent. A missing required one MUST be 422 `paramRequired`, an unparsable one 422 `paramInvalid`, an undeclared name
400 `unknownParam`, a repeated one 400 `paramRepeated`.

#### Scenario: Parameter narrows the list
- **GIVEN** the sample's `AllProducts` with `maxPrice` and products priced 100.00, 250.00 and 999.00
- **WHEN** a Manager sends `GET /api/list/catalogue/ProductList?p.maxPrice=250`
- **THEN** the items are the products priced 100.00 and 250.00 and `total` is 2

#### Scenario: Missing required parameter
- **GIVEN** a query with `params: { brand: { ref: Brand, required: true } }`
- **WHEN** a client sends `GET /api/query/catalogue/ProductsOfBrand`
- **THEN** the response is 422 with one error on field `p.brand`, code `paramRequired`, message `Brand is required.`

#### Scenario: Invalid value
- **WHEN** a client sends `GET /api/list/catalogue/ProductList?p.maxPrice=cheap`
- **THEN** the response is 422 with an error on field `p.maxPrice`, code `paramInvalid`, saying Max price needs a number such as 12.50

#### Scenario: Undeclared parameter in the request
- **WHEN** a client sends `GET /api/list/catalogue/ProductList?p.minPrice=1`
- **THEN** the response is 400 with code `unknownParam` on `p.minPrice`, listing the parameter `maxPrice`

#### Scenario: Permission checked first
- **GIVEN** a caller without read on Product
- **WHEN** the caller sends `GET /api/list/catalogue/ProductList?p.maxPrice=cheap`
- **THEN** the response is 403, not 422

### Requirement: Omitted optional parameters
A comparison whose optional parameter is not supplied SHALL be left out as if it were not written: removed from its
`all` or `any`, an `all`, `any` or `not` left empty is removed in turn, and a `where` left empty means no condition.
The live-row condition, views, user filters and row filters MUST still apply.

#### Scenario: Sample list without the parameter
- **GIVEN** the sample's `AllProducts` with `where: { field: price, op: le, value: { param: maxPrice } }`
- **WHEN** `GET /api/list/catalogue/ProductList` is sent without `p.maxPrice`
- **THEN** every product the caller may read is listed, and the compiled SQL equals the SQL of a query without `where`

#### Scenario: Inside any
- **GIVEN** `where: { any: [ { status: Active }, { field: price, op: le, value: { param: maxPrice } } ] }`
- **WHEN** the query runs without `maxPrice`
- **THEN** only Active products are returned

#### Scenario: Inside not
- **GIVEN** `where: { not: { field: price, op: gt, value: { param: maxPrice } } }`
- **WHEN** the query runs without `maxPrice`
- **THEN** every live product is returned

### Requirement: Parameter results on every provider
A parameter SHALL compare like a literal of its type on every provider: `contains` and `startsWith` fold ASCII
letters only and treat `%`, `_` and `\` in the value as literal characters, dates and date-times compare as dates and
UTC instants, and decimals use each provider's numeric binding form (SQLite REAL, PostgreSQL numeric).
#### Scenario: Wildcards in a text parameter
- **GIVEN** products named `50% off` and `500 off`, and `where: { field: name, op: contains, value: { param: text } }`
- **WHEN** the query runs with `p.text=0%25` on SQLite and PostgreSQL
- **THEN** both return only `50% off`

#### Scenario: Decimal boundary
- **GIVEN** products priced 10.49, 10.50 and 10.51 and `where: { field: price, op: le, value: { param: maxPrice } }`
- **WHEN** the query runs with `p.maxPrice=10.50` on SQLite and PostgreSQL
- **THEN** both return the products priced 10.49 and 10.50

### Requirement: Integer query threshold range
Integer query thresholds SHALL retain the signed Int64 range on both providers without stored Int32 conversion
narrowing them (decided during apply). Stored-field and literal-condition validation is unchanged.

#### Scenario: Int64 threshold beyond a stored int field
- **GIVEN** an integer query parameter comparing an integer field on SQLite and PostgreSQL
- **WHEN** the query runs with `3000000000`
- **THEN** both providers bind the Int64 threshold and execute without an Int32 conversion error

### Requirement: Datetime query parameter precision
Datetime parameters MUST resolve to years 0001–9999 UTC with millisecond precision. Nonzero submillisecond digits
MUST be refused with 422 `paramInvalid`, not rounded or truncated; extra trailing fractional zero digits are accepted
(decided during apply). Stored-field and literal-condition validation is unchanged.

#### Scenario: Submillisecond datetime parameter refused
- **GIVEN** a datetime query parameter `since`
- **WHEN** either provider receives `p.since=2026-03-01T00:00:00.0005Z`
- **THEN** the response is 422 `paramInvalid` on `p.since`, with the normal datetime message

#### Scenario: Extra fractional zero digits accepted
- **GIVEN** a datetime query parameter `since`
- **WHEN** either provider receives `p.since=2026-03-01T01:00:00.0010000+01:00`
- **THEN** the query binds the UTC instant `2026-03-01T00:00:00.001Z` without rounding

### Requirement: Decimal query threshold precision
Decimal parameters MUST retain the precision accepted by parsing. A compared column's storage precision or scale
MUST NOT restrict or round a decimal query parameter. Stored writes retain their field precision and scale validation.

#### Scenario: Decimal threshold beyond the field scale
- **GIVEN** products priced 10.50 and 10.51 in a scale-2 field and a decimal `maxPrice` parameter
- **WHEN** the query runs with `p.maxPrice=010.505` on SQLite and PostgreSQL
- **THEN** both return only the product priced 10.50, binding 10.505 without rounding or a field-scale error
