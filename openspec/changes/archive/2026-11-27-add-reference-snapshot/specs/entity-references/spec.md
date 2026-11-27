# Spec Delta: entity-references

## ADDED Requirements

### Requirement: Reference condition declaration
A reference field of an entity or child entity MAY declare `refWhen: <condition>`, an ADR-0002 condition on the target's fields and reference paths. A parameter in it, `refWhen` on a field that is not a reference or on a command input, and a path the target does not have MUST be KARU340.

#### Scenario: Active products only
- **GIVEN** CartLine with `product: { ref: Catalogue.Product, refWhen: { status: Active } }`
- **WHEN** the metamodel is built
- **THEN** `product` has the reference condition `status = Active` on Product

#### Scenario: Unknown target field
- **GIVEN** `product: { ref: Catalogue.Product, refWhen: { state: Active } }` and Product with the field `status`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU340 at `state`, asking "did you mean 'status'?"

#### Scenario: Parameter in a reference condition
- **GIVEN** `refWhen: { status: { param: wanted } }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU340 at `param`, saying a reference condition has no parameters

### Requirement: Reference conditions checked when the reference is set
A reference with `refWhen` SHALL be checked, after liveness and ownership, whenever it is set or changed: on create, on an update or handler change that changes it, on a new or re-linked child item, on a collection command's added item, and on trusted platform writes. A target that does not match MUST be the error `reference` saying "<Target> <id> is not available.". An unchanged reference SHALL NOT be checked.

#### Scenario: Add a discontinued product
- **GIVEN** an open cart and product 4 with `status` Discontinued
- **WHEN** the owner runs AddItem with product 4
- **THEN** the response is 422 with `reference` at `product`, saying "Product 4 is not available.", and the cart is unchanged

#### Scenario: Product discontinued after it was added
- **GIVEN** a cart line for product 4, added while it was Active, and product 4 now Discontinued
- **WHEN** the owner runs AddItem with product 4 (merged into the line) and then RemoveItem for another product
- **THEN** both succeed, because the line's reference does not change

#### Scenario: Nested create by a handler
- **GIVEN** that cart
- **WHEN** the owner places the order and the handler creates the Order with a line for product 4
- **THEN** the response is 422 with a `handler` error saying "Product 4 is not available.", and nothing is written

#### Scenario: Same answers on every provider
- **WHEN** the scenarios above run on SQLite and on PostgreSQL
- **THEN** the responses are equal
