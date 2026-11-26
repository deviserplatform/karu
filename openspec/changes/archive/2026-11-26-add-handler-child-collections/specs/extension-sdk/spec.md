# Spec Delta: extension-sdk

## ADDED Requirements

### Requirement: Collections in the entity schema
An aggregate root's `EntitySchema` SHALL list its child collections, each name mapped to the child's schema without the owner field. A collection name MUST NOT repeat a field name.

#### Scenario: Name clash
- **GIVEN** an entity schema with a field `lines`
- **WHEN** it is built with a collection also named `lines`
- **THEN** the constructor throws `ArgumentException`

### Requirement: Children in records
An `EntityRecord` SHALL expose the children it carries through `Children(collection)`, and `FromJson`, `Create` and `WriteTo` MUST read and write each carried collection as an array of child records after the fields.

#### Scenario: Round trip
- **GIVEN** an Order record created with one line `{ id: 5, product: (2, "Mug"), quantity: 3 }`
- **WHEN** it is written to JSON and read back
- **THEN** `Children("lines")` holds one line with id 5, product display "Mug" and quantity 3, and the JSON is unchanged

### Requirement: Unknown and unloaded collections
`Children` MUST throw `UnknownFieldException` for a name that is neither a field nor a collection, and `InvalidOperationException` for a collection the record does not carry; it MUST never return an unloaded collection as empty.

#### Scenario: Unloaded collection
- **GIVEN** an Order record created without `lines`
- **WHEN** a handler calls `Children("lines")`
- **THEN** it throws `InvalidOperationException`, and `HasChildren("lines")` is false

### Requirement: Replacing a collection
`HandlerResult.SetChildren(collection, items)` SHALL replace a child collection with the data API's replace semantics: an item with `id` updates that live child, an item without adds one, and a live child left out is deleted. The change MUST travel in the result's `changes` under the collection name as a JSON array.

#### Scenario: Change on the wire
- **GIVEN** a handler that returns `SetChildren("lines", [{ id: 5, product: 2, quantity: 4 }, { product: 9, quantity: 1 }])`
- **WHEN** the invoker runs it
- **THEN** `changes.lines` is `[{"id":5,"product":2,"quantity":4},{"product":9,"quantity":1}]`

### Requirement: Misfit collection changes fail
The invoker MUST fail the call when a replaced collection is unknown, an item names an unknown or computed child field, a value does not fit its field, or an id is not a positive whole number.

#### Scenario: Misfit item
- **GIVEN** a handler that sets `quantity` of a line to `"many"`
- **WHEN** the invoker runs it
- **THEN** the result is a failure that names `quantity` as an int
