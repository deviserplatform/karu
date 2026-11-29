# reference-snapshots Specification

## Purpose
Snapshot fields (ADR-0034): a field declared `snapshot: <reference>.<path>` takes the type of the field at the end of its path and is copied from the referenced record when the reference is set, then kept read-only. The platform copies it on every save path, trusted writes included, inside the save transaction and before calculations, rules and the handler, so a later change to the source leaves the copy unchanged.

## Requirements

### Requirement: Snapshot declaration
A field of an entity or child entity MAY declare `snapshot: <path>` instead of `type`, `ref` or `value`. The path MUST start with a reference field of the same entity, follow only reference fields, and end at a stored scalar field or value-object part. Otherwise, or with any key other than `renamedFrom`, loading MUST fail with KARU339.

#### Scenario: Line snapshots
- **GIVEN** OrderLine with `product: Catalogue.Product`, `sku: { snapshot: product.sku }` and `taxClass: { snapshot: product.category.taxClass }`
- **WHEN** the metamodel is built
- **THEN** `sku` and `taxClass` are read-only snapshots of `product`, with the paths `product.sku` and `product.category.taxClass`

#### Scenario: Path that ends at a reference
- **GIVEN** `category: { snapshot: product.category }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU339 at `product.category`, saying a snapshot ends at a field that is not a reference

#### Scenario: Misspelt segment
- **GIVEN** `sku: { snapshot: product.skew }` and Product with the field `sku`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU339 at `product.skew`, asking "did you mean 'sku'?"

#### Scenario: Snapshot with a type
- **GIVEN** `sku: { snapshot: product.sku, type: string }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU339 at `type`, saying a snapshot takes its type from `product.sku`

### Requirement: Snapshot use restrictions
A snapshot field MUST NOT be named in a command's `sets`, as an ownership `field` or as a collection `key`, and MUST NOT be a command input. Snapshots that lead back to themselves MUST fail. Each case is KARU339.

#### Scenario: Sets a snapshot
- **GIVEN** Invoice with `customerName: { snapshot: customer.name }` and a command on Invoice with `sets: { customerName: Eve }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU339 at `customerName` in the sets

#### Scenario: Snapshot cycle
- **GIVEN** `A.x: { snapshot: b.y }` and `B.y: { snapshot: a.x }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU339 at `b.y`, naming the cycle

### Requirement: Snapshot field type
A snapshot field SHALL take the type, value constraints and named type of its source field, but not its `unique`, `default` or conditions. It SHALL be required exactly when its first reference, every reference on the path and the source field are required.

#### Scenario: Same column as before
- **GIVEN** a migrated model where OrderLine has `sku: { type: string, max: 40, required: true }` and Product has a required `sku: { type: string, max: 40, unique: true }`
- **WHEN** OrderLine's field becomes `sku: { snapshot: product.sku }` and `migrations check` runs
- **THEN** no migration is needed

#### Scenario: Optional path
- **GIVEN** Invoice with `customer: Customers.Customer?` and `customerName: { snapshot: customer.name }`
- **WHEN** the metamodel is built
- **THEN** `customerName` is an optional string with the maximum length of Customer's `name`

### Requirement: Snapshot copied when the reference is set
The platform SHALL copy a snapshot's value from its path, in the save transaction and before calculations, rules and the handler, when the record or child item is created, or when its first reference changes. On every other save the stored value SHALL be kept and SHALL be what calculations, rules and handlers see.

#### Scenario: New order line
- **GIVEN** product 4 with `sku` P-4, `price` 12.50 and category Books with `taxClass` Reduced
- **WHEN** a pending order gets a new line for product 4 through AddOrderItem
- **THEN** the line has `sku` P-4, `unitPrice` 12.50 and `taxClass` Reduced, and the command's handler sees them

#### Scenario: Later price change
- **GIVEN** that line
- **WHEN** product 4's price becomes 15.00 and the line's quantity changes through ChangeOrderItem
- **THEN** the line keeps `unitPrice` 12.50

#### Scenario: Reference changed
- **GIVEN** an Invoice with `customer` 7 and `customerName` Ann
- **WHEN** an update sets `customer` to 8, whose name is Bob
- **THEN** `customerName` is Bob

#### Scenario: Same values on every provider
- **WHEN** the scenarios above run on SQLite and on PostgreSQL
- **THEN** the stored values are equal

### Requirement: Snapshot fields are read-only
A record body or child item that sends a snapshot field MUST get `readOnly` at that field. Trusted platform code MAY send a snapshot value in the write that sets or changes its reference; the value SHALL be checked with the field's rules and kept. Any other different value sent by trusted code MUST fail the request; an equal value SHALL be ignored.

#### Scenario: Client sends a snapshot
- **WHEN** a caller updates an Invoice with `customerName: Eve`, or an order's lines with `unitPrice: 0.01` on the first line
- **THEN** the response is 422 with `readOnly` at `customerName`, or at `lines[0].unitPrice`, and nothing is written

#### Scenario: Replacement keeps old prices
- **GIVEN** a paid order whose line has `unitPrice` 12.50, and product 4 now priced 15.00
- **WHEN** a handler creates a replacement order whose line for product 4 sends `unitPrice` 12.50
- **THEN** the replacement's line has `unitPrice` 12.50

#### Scenario: Handler changes a snapshot
- **WHEN** a handler returns a change of an existing line's `unitPrice` without changing its `product`
- **THEN** the request fails naming the handler and the snapshot field, and nothing is written

### Requirement: Snapshot fields in UI metadata and generated code
UI metadata SHALL mark a snapshot field read-only on detail pages and in child grids, and SHALL leave it out of create pages. Generated typed accessors SHALL use the source field's C# type.

#### Scenario: Order line metadata
- **WHEN** the UI metadata of an Order with snapshot line fields is computed
- **THEN** the lines grid shows `sku` and `unitPrice` read-only

#### Scenario: Shared enum type
- **GIVEN** `taxClass: { snapshot: product.category.taxClass }`, where Category's `taxClass` is `Tax.TaxClass`
- **WHEN** the extension generator runs
- **THEN** the OrderLine accessor for `taxClass` returns the generated `TaxClass` enum
