# domain-events Specification

## Purpose

Declares the domain events a feature publishes and lets commands emit them. An event fires only when its command lists
it, and its payload is filled from the command's input and the record it wrote.

## Requirements

### Requirement: Event declaration
A feature MAY declare `events`, keyed by PascalCase name. Each event MAY declare `fields`, mapping camelCase names to a
type: string, int, decimal, bool, date or datetime. Event names MUST be unique among the feature's element names. Any
other type MUST be a schema error.

#### Scenario: Events load
- **GIVEN** `events: { ProductRepriced: { fields: { sku: string, price: decimal, percent: decimal } } }`
- **WHEN** the model is loaded and the metamodel built
- **THEN** feature `catalogue` holds event `Catalogue.ProductRepriced` with fields sku (string), price (decimal) and percent (decimal) in that order

#### Scenario: Reference type in an event
- **GIVEN** an event field `product: ref`
- **WHEN** the model is loaded
- **THEN** loading fails with a schema error at `ref` listing string, int, decimal, bool, date and datetime

#### Scenario: Event named like a command
- **GIVEN** a command `RepriceProduct` and an event `RepriceProduct` in the same feature
- **WHEN** the model is loaded
- **THEN** loading fails with an error at the event name saying `RepriceProduct` is already a command in this feature

### Requirement: Emits on commands
A custom command and an explicit `kind: create`, `update` or `delete` command MAY declare `emits`, one event name or a
list. Each MUST name an event of the command's own feature, at most once. Otherwise it MUST be KARU923, with a
did-you-mean for a close event name. `emits` alone MUST NOT count as something for a command to do.

#### Scenario: Misspelt event
- **GIVEN** `emits: ProductRepricd` and an event `ProductRepriced`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU923 at `ProductRepricd` asking "did you mean 'ProductRepriced'?"

#### Scenario: Event of another feature
- **GIVEN** a catalogue command with `emits: Orders.OrderShipped`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU923 at `Orders.OrderShipped`, saying a command emits events of its own feature `catalogue`

### Requirement: Event payload resolves at load
For every command that emits an event, each event field SHALL resolve by name to the command's input first, then to a
field of the command's entity. A field resolving to nothing, to a reference, id or calculated-only field, or to another
type MUST be KARU924 at the `emits` item. An enum field MAY fill a string event field.

#### Scenario: Field from neither input nor record
- **GIVEN** `ProductRepriced` with field `reason: string`, emitted by `RepriceProduct`, which has no input `reason` and whose entity has no field `reason`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU924 at `ProductRepriced` in `emits`, saying field `reason` is neither an input of `RepriceProduct` nor a field of `Product`

#### Scenario: Type differs
- **GIVEN** an event field `price: int` emitted by a command on Product, whose `price` is a decimal
- **WHEN** the model is loaded
- **THEN** loading fails with KARU924, saying event field `price` is int but `Product.price` is decimal

#### Scenario: Status as text
- **GIVEN** an event field `status: string` emitted by a command on Product, whose `status` is an enum
- **WHEN** the model is loaded
- **THEN** loading succeeds

### Requirement: Events fire only when emitted
An event SHALL fire only when the command that ran lists it in `emits`, once per listed event in list order, after the
command's write and inside its transaction. The implicit create, update and delete MUST NOT fire events. A command that
is refused or fails before its write MUST NOT fire its events.

#### Scenario: Plain update fires nothing
- **GIVEN** Product with no explicit `kind: update` command and a subscriber on `ProductRepriced`
- **WHEN** a client updates a product's price
- **THEN** no event fires and the subscriber is not called

#### Scenario: Refused command fires nothing
- **GIVEN** `RepriceProduct` emits `ProductRepriced` and is available for Active products only
- **WHEN** a Manager runs it on a Draft product
- **THEN** the response is 409 `notAvailable`, and no event fires

### Requirement: Event payload at run time
A fired event SHALL carry its qualified name, the source entity's qualified name, the source record's id, and each
declared field. A field takes the input value of that name when the command has such an input, else the value of the
record as written (after the handler), null when unset. A delete fills fields from the record as it was before the
delete.

#### Scenario: Payload of ProductRepriced
- **GIVEN** product 7 with sku `TV-55` and price `100.00`, and the sample's `RepriceProduct`
- **WHEN** a Manager reprices it by 10 percent
- **THEN** the event `Catalogue.ProductRepriced` carries source `Catalogue.Product` id 7, sku `TV-55`, price `110.00` and percent `10`

### Requirement: Unemitted event warning
An event that no command lists in `emits` SHALL be a KARU927 warning at its name.

#### Scenario: Declared but never emitted
- **GIVEN** an event `ProductArchived` that no command emits
- **WHEN** the model is loaded
- **THEN** loading succeeds with a KARU927 warning at `ProductArchived`
