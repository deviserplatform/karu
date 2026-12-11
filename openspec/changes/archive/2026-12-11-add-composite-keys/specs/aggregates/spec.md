# Spec Delta

## ADDED Requirements

### Requirement: A composite-keyed entity may be a child
A composite-keyed entity (`key: [...]`) MAY be named as the entity of a root's child collection, even though it is
not a target of ordinary references. It MUST NOT itself declare `children:`. When one of its key parts is a
reference to the collection's root, that part IS the owner: the child gets no separate hidden owner column, the
reference field is an ordinary visible key field, and it is still excluded from the collection's JSON the way a
plain owner field is on every other child.

#### Scenario: Order line as a composite child
- **GIVEN** `Order` (default id) with `children: { lines: OrderLine }`, and `OrderLine` with `key: [order, product]`
  and `order: { ref: Order }`
- **WHEN** the model is loaded
- **THEN** loading succeeds; `OrderLine` has no separate owner column, and `order` is both its owner and the first
  part of its key

#### Scenario: Composite child cannot own children
- **GIVEN** `OrderLine` with `key: [order, product]` named as a child, and `OrderLine` declaring `children: { notes: OrderLineNote }`
- **WHEN** the model is loaded
- **THEN** loading fails at `children` saying a composite-keyed entity cannot own children

### Requirement: Composite child rows are matched by every key column
Reading, updating, soft-deleting and cascading a composite-keyed child collection SHALL match a row by every key
column, not by a single id. An item in a submitted collection is the live child whose full key (owner part plus every
other key part) equals the item's, never by position.

#### Scenario: Update one line among several
- **GIVEN** order 10248 with lines for products 11 and 42
- **WHEN** a PUT changes the quantity of the line for product 11 and leaves the line for product 42 as read
- **THEN** only the row matching `order_id = 10248 AND product_id = 11` is updated

#### Scenario: Omitted line is soft-deleted by its full key
- **GIVEN** order 10248 with lines for products 11 and 42
- **WHEN** a PUT lists only the line for product 11
- **THEN** the line matching `order_id = 10248 AND product_id = 42` is soft-deleted, and no other order's rows are touched
