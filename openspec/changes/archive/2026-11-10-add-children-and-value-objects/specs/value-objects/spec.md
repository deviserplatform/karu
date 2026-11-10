# Spec Delta: value-objects

## Purpose

Lets a feature declare value objects, groups of scalar fields such as an address, that entities hold as one field,
stored as flattened columns and exchanged as nested JSON objects.

## ADDED Requirements

### Requirement: Value object declaration
A feature SHALL support `valueObjects:` keyed by unique PascalCase names, each with a nonempty `fields` map of scalar
fields using `type`, `required`, `min`, `max`, `values`, `precision`, `scale`, enum `default` and `renamedFrom`. A
value-object field MUST NOT use `ref`, `value`, `computed`, `stored` or `unique`; these are positioned errors.

#### Scenario: Address loads
- **GIVEN** `valueObjects: { Address: { fields: { line1: { type: string, required: true, max: 120 }, city: { type: string, required: true, max: 80 }, country: { type: string, required: true, max: 2 } } } }`
- **WHEN** the model loads
- **THEN** it loads, and the metamodel holds `Customers.Address` with the parts line1, city and country in order

#### Scenario: Reference inside a value object
- **GIVEN** a value object field `owner: { ref: Customer }`
- **WHEN** the model loads
- **THEN** loading fails with a schema error at `owner` that lists the allowed keys

#### Scenario: Name clash with an entity
- **GIVEN** a value object and an entity both named `Address` in one feature
- **WHEN** the model loads
- **THEN** loading fails with a duplicate-name error naming both declarations

### Requirement: Value fields on entities
An entity field `{ value: <Name> }` or `{ value: <Feature>.<Name> }` SHALL hold one value object, with optional
`required` and `renamedFrom`. An unknown name MUST be an error with a did-you-mean hint. A value field MUST
NOT appear in command inputs, event payloads or `sets`, MUST NOT be `unique`, and is never a record's display field.

#### Scenario: Unknown value object
- **GIVEN** a field `billing: { value: Adress }` and a value object `Address`
- **WHEN** the model loads
- **THEN** loading fails at `Adress` asking "did you mean 'Address'?"

#### Scenario: Value object in a command input
- **GIVEN** a command input `shipTo: { value: Address }`
- **WHEN** the model loads
- **THEN** loading fails at `shipTo` saying command inputs take scalar fields only

### Requirement: Flattened storage
Each part of a value field SHALL be one column named `<field>_<part>` in snake case, typed as the part's type. A part
column MUST be NOT NULL only when both the value field and the part are required. A flattened column that clashes
with another column of the table MUST be a load error naming both fields.

#### Scenario: Billing columns
- **GIVEN** Customer with `billing: { value: Address, required: true }` and Address parts line1 (required) and line2 (optional)
- **WHEN** the first migration is generated
- **THEN** `customers_customer` has `billing_line1` NOT NULL and `billing_line2` nullable

#### Scenario: Column clash
- **GIVEN** Customer with `billing: { value: Address }` and a string field `billingCity`, and Address has a part `city`
- **WHEN** the model loads
- **THEN** loading fails naming `billing.city` and `billingCity`, which both map to `billing_city`

### Requirement: Value field JSON
Records SHALL carry a value field as a nested object with every part in declaration order, each in the part's JSON
format, or `null` when the field is optional and every part column is NULL. Writes SHALL accept the same object or
`null`. An unknown part key MUST be 422 `unknownField` at `<field>.<part>`.

#### Scenario: Round trip on SQLite and PostgreSQL
- **GIVEN** a customer posted with `billing: { "line1": "Main St 1", "line2": null, "city": "Berlin", "postalCode": "10115", "country": "DE" }`
- **WHEN** it is read back on SQLite, and on PostgreSQL when a test server is available
- **THEN** `billing` equals the posted object on both providers

#### Scenario: Optional value field left empty
- **GIVEN** an optional value field `shipping`
- **WHEN** a record is created without `shipping`
- **THEN** every `shipping_*` column is NULL and the record reads `shipping: null`

### Requirement: Value field validation
A required value field MUST be present and not null. When a value field holds an object, each part SHALL be checked
with the field rules, and errors SHALL name `<field>.<part>`. A non-object value MUST be 422 `type` at the field.

#### Scenario: Missing city
- **WHEN** a customer is posted with `billing` lacking `city`
- **THEN** the response is 422 with `{ "field": "billing.city", "code": "required" }` and nothing is stored

#### Scenario: Required value field missing
- **WHEN** a customer is posted without `billing`
- **THEN** the response is 422 with `{ "field": "billing", "code": "required" }`

### Requirement: Value fields in migrations
Adding, dropping or retyping a value field or a value-object part SHALL alter every table that uses it, part by part,
with the add-alter-migrations rules for columns. `renamedFrom` on a value field SHALL rename all its part columns;
`renamedFrom` on a part SHALL rename that part's column in every using table.

#### Scenario: Part added
- **GIVEN** a committed snapshot with Address used by Customer and CustomerAddress, and Address gains an optional part `region`
- **WHEN** `karu migrations add` runs
- **THEN** each dialect's script adds `billing_region` to `customers_customer` and `address_region` to `customers_customer_address`

#### Scenario: Value field renamed
- **GIVEN** a committed snapshot with Customer field `billing`, and the model declares `invoiceAddress: { value: Address, required: true, renamedFrom: billing }`
- **WHEN** the script is generated and applied
- **THEN** every `billing_*` column is renamed to `invoice_address_*` with its values kept

#### Scenario: Required part added to rows that exist
- **GIVEN** customers in the database, and Address gains a required part `region` without a default
- **WHEN** `karu migrations add` runs
- **THEN** each script holds a `karu_review('Customers.Customer.billing.region: ...')` placeholder and the output lists it

### Requirement: Value object paths
Query `select`, `where` and `orderBy`, grid columns, `userFilters` and views SHALL accept `<field>.<part>` paths into value fields, also after a reference path. A path that ends at the value field itself MUST be an error. Results MUST be the same on every provider.

#### Scenario: Customers by city
- **GIVEN** a query from Customer selecting `name` and `billing.city`, ordered by `billing.city`
- **WHEN** it runs on SQLite and on PostgreSQL
- **THEN** rows carry `"billing.city"` and are ordered by it, with the same order on both providers

#### Scenario: Whole value field in a path
- **GIVEN** a query selecting `billing`
- **WHEN** the model loads
- **THEN** loading fails at `billing` saying a value field is selected by its parts, such as `billing.city`
