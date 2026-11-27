# Spec Delta: extension-sdk

## ADDED Requirements

### Requirement: Typed handler data calls for declared targets
For every query, custom command and root entity named in at least one supplied command handler contract's `data:` list, the generator SHALL emit one extension method on `IHandlerData` in the target feature's `<Feature>Data` class, named after the query, the command, or `Create<Entity>`. A target that no supplied contract declares MUST NOT get a method.

#### Scenario: Declared targets get methods
- **GIVEN** `Work: { kind: commandHandler, input: Item, data: { queries: [Items], creates: [Log], commands: [Archive] } }` and an undeclared query `Others`
- **WHEN** the extension project builds
- **THEN** `ItemsData` has the extension methods `Items`, `CreateLog` and `Archive`, and no method `Others`

#### Scenario: Removing the last grant breaks the build
- **GIVEN** a helper calling `data.Archive(id)` and `Archive` named only in `Work`'s `data:` list
- **WHEN** `Archive` is removed from that list and the project builds
- **THEN** the build fails at the call

#### Scenario: Cross-feature target without its file
- **GIVEN** `data: { queries: [Catalogue.StockByProduct] }` and no `catalogue.app.yaml` among the additional files
- **WHEN** the extension project builds
- **THEN** it fails with KARUG002 at `Catalogue.StockByProduct`, asking to supply that feature's file

### Requirement: Typed handler data calls keep the run-time grant
Each generated handler data method SHALL call the existing `Query`, `Run` or `Create` with the target's qualified name, so the runtime refuses a target that the running contract does not declare, with the same message as a string call.

#### Scenario: The grant is still checked at run time
- **GIVEN** `Other: { kind: commandHandler, input: Item }` with no `data:` list, whose handler calls `context.Data.Archive(id)` through a shared helper
- **WHEN** its command runs
- **THEN** the call fails with the same message as `context.Data.Run("Archive", id)`, and the write rolls back

### Requirement: Typed handler data queries
A generated query method SHALL take the query's `params` as typed parameters, required ones first and optional ones as nullable with a null default, each in declaration order, and SHALL return every row of the query as the `from` entity's typed view, reading all pages. A `ref:` parameter MUST be a record id (`long`). A null optional parameter MUST be left out of the call.

#### Scenario: Typed rows
- **GIVEN** `StockByProduct: { from: Stock, select: [id], params: { productId: { ref: Product, required: true } }, where: { product: { param: productId } } }` and a stock row with onHand 5 for product 3
- **WHEN** a handler calls `context.Data.StockByProduct(3)`
- **THEN** it gets one `Stock` with `OnHand` 5, and passing a string for `productId` fails compilation

#### Scenario: Every page
- **GIVEN** a query matching 230 rows
- **WHEN** a handler calls its generated method
- **THEN** it gets 230 rows in the query's order

#### Scenario: Renamed parameter
- **GIVEN** a handler calling `data.StockByProduct(productId: 3)`
- **WHEN** the parameter is renamed to `product` in YAML and the project builds
- **THEN** the build fails at the call

### Requirement: Typed handler data commands and creates
A generated command method SHALL take the record id and a generated `<Command>Args`; a generated create method SHALL take a generated `<Entity>Values` and return the new id. Their properties SHALL use the types of the entity views, with a reference as `long`, a value field as its `<ValueObject>Value` and a child collection as a list of `<Child>Values`. Computed fields MUST NOT appear.

#### Scenario: Run a command with typed input
- **GIVEN** the custom command `ReserveStock` on Stock with input `quantity: { type: int, required: true }`
- **WHEN** a handler calls `context.Data.ReserveStock(7, new() { Quantity = 2 })`
- **THEN** the runtime runs `ReserveStock` on stock 7 with quantity 2, as `Run("ReserveStock", 7, { quantity: 2 })` would

#### Scenario: Create a root with children and a value field
- **GIVEN** an aggregate `Order` with a value field `shipping: Address` and a collection `lines` of `OrderLine`
- **WHEN** a handler creates it with `Shipping = new AddressValue(...)` and two `OrderLineValues`
- **THEN** the order and both lines exist, and the order's shipping parts equal the value given

### Requirement: Required members of typed handler data writes
A field required in the model without a default, other than the ownership field and a snapshot field, MUST be a C# `required` member of its write class. Every other property MUST be nullable and SHALL be left out of the call when null.

#### Scenario: Missing required value
- **GIVEN** `Reservation` with required fields `order`, `stock` and `quantity`, and `status` with a default
- **WHEN** a handler calls `context.Data.CreateReservation(new() { Order = 1, Stock = 7 })`
- **THEN** the build fails because `Quantity` is required, and `Status` may be left out

#### Scenario: Platform fields are optional
- **GIVEN** `Order` with ownership field `owner` (required) and an `OrderLine` snapshot field `sku`
- **WHEN** the extension project builds
- **THEN** `OrderValues.Owner` and `OrderLineValues.Sku` are nullable and not required

### Requirement: Typed handler data name collisions
The generator MUST report KARUG003 when a generated handler data method, class, parameter or property name collides with another in the same scope, for example a custom command `CreateLog` next to the created entity `Log`.

#### Scenario: Create name collides with a command
- **GIVEN** a custom command `CreateLog` and the entity `Log`, both named in `data:` lists
- **WHEN** the extension project builds
- **THEN** it fails with KARUG003 at the second `data:` entry

### Requirement: Query all pages from handler data
The SDK SHALL provide `QueryAll` on `IHandlerData`, which returns every row of a handler data query by reading its pages in order until the rows reach the total or a page is empty. The string calls of `IHandlerData` MUST keep working unchanged.

#### Scenario: QueryAll against the fake
- **GIVEN** a `FakeHandlerData` answering `HeldReservations` with 150 rows
- **WHEN** a test calls `data.QueryAll("HeldReservations", { orderId: 4 })`
- **THEN** it gets the 150 rows in order, and the fake recorded two query calls, pages 1 and 2 of size 100
