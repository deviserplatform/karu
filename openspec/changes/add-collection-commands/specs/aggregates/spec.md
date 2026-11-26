# Spec Delta: aggregates

## ADDED Requirements

### Requirement: Unique keys in a collection
When a collection declares a `key`, two live items of one root MUST NOT have the same key value. Every save that proposes the collection (data API create and update, a handler's collection change, a collection command) MUST refuse a duplicate with 422 `duplicateKey` at `<collection>[<n>].<key>` of the later item, and write nothing.

#### Scenario: Product listed twice in an update
- **GIVEN** a cart whose `lines` are keyed by `product`
- **WHEN** a PUT carries `lines: [ { "product": 5, "quantity": 1 }, { "product": 5, "quantity": 2 } ]`
- **THEN** the response is 422 with `{ "field": "lines[1].product", "code": "duplicateKey" }` and nothing changes

#### Scenario: Handler duplicates a key
- **GIVEN** the same cart
- **WHEN** a handler returns `SetChildren("lines", ...)` with two items for product 5
- **THEN** the command fails as an extension failure and nothing is written
