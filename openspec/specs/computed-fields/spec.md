# computed-fields Specification

## Purpose
Lets an entity hold values computed by C# calculations. A stored value is a column that queries can use and that is
recalculated whenever its record is saved. A value that is not stored is calculated each time the record is read.

## Requirements

### Requirement: Computed field declaration
A field MAY declare `computed: <Calculation>` and `stored: true`. The contract MUST be a calculation whose input is the
field's entity and whose output equals the field's `type` (KARU902, did-you-mean for a close contract name). A computed
field MAY also declare `precision` and `scale` (decimal), and `renamedFrom` when stored. Any other key, or `stored`
without `computed`, MUST be KARU903.

#### Scenario: Stored computed field loads
- **GIVEN** Product with `premium: { type: bool, computed: IsPremium, stored: true }` and the calculation `IsPremium` on Product with output bool
- **WHEN** the metamodel is built
- **THEN** `premium` is computed by `Catalogue.IsPremium`, stored, read-only and not required

#### Scenario: Output type differs
- **GIVEN** `premium: { type: string, computed: IsPremium }` and `IsPremium` with output bool
- **WHEN** the model is loaded
- **THEN** loading fails with KARU902 at `IsPremium`, saying the calculation returns bool and the field is string

#### Scenario: Computed by a rule
- **GIVEN** `premium: { type: bool, computed: PremiumNeedsWarranty }`, where `PremiumNeedsWarranty` is a rule
- **WHEN** the model is loaded
- **THEN** loading fails with KARU902 at `PremiumNeedsWarranty`, saying `computed` names a calculation

#### Scenario: Required computed field
- **GIVEN** `premium: { type: bool, computed: IsPremium, required: true }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU903 at `required`, listing the keys a computed field may declare

#### Scenario: Stored without computed
- **GIVEN** `price: { type: decimal, stored: true }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU903 at `stored`, saying `stored` needs `computed`

#### Scenario: Computed command input
- **GIVEN** a command input `{ type: bool, computed: IsPremium }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU903 at `computed`, saying it applies to entity fields only

### Requirement: Storage of computed fields
A stored computed field SHALL be a nullable column in the snapshot, the DDL and the alter migrations, like an optional
field. A computed field that is not stored MUST have no column, and the migration generator MUST ignore it.

#### Scenario: Adding a stored field to an existing entity
- **GIVEN** a committed snapshot of Product and the model adds `premium: { type: bool, computed: IsPremium, stored: true }`
- **WHEN** `karu migrations add` runs
- **THEN** each dialect's script adds the nullable column `premium` and fills no value, and the snapshot holds `premium` as not required

#### Scenario: Field that is not stored has no column
- **GIVEN** Product with `label: { type: string, computed: ProductLabel }`
- **WHEN** the DDL for a new Product table is generated
- **THEN** it has no column for `label`

### Requirement: Recalculated on save
Every stored computed field of a record SHALL be calculated whenever the record is saved, by create, update or a custom
command. It is calculated after the field checks pass and before the rules run, in the save's transaction, and written
with the record. The input is the record as it would be stored, with the id (null on create).

#### Scenario: Create sets the stored value
- **WHEN** a client posts a Product with price `1299.00`
- **THEN** the response is 201 with `premium: true`, and the stored row holds true

#### Scenario: Update recalculates
- **GIVEN** a premium product with price `1299.00`
- **WHEN** a client updates its price to `499.00`
- **THEN** the response is 200 with `premium: false`

#### Scenario: Command recalculates
- **GIVEN** a Draft product, and a calculation that reads `status`
- **WHEN** a client runs `PublishProduct` on it
- **THEN** the stored value is calculated from the record with status `Active`, in the command's transaction

#### Scenario: Invalid body calls no calculation
- **WHEN** a client posts a Product without `name`
- **THEN** the response is 422 `required` on `name`, and no calculation is invoked

### Requirement: Calculated on read when not stored
A computed field that is not stored SHALL be calculated from the stored record each time the data API returns the
record: read by id, entity list, create, update and command responses.

#### Scenario: Read calculates the value
- **GIVEN** Product with `label: { type: string, computed: ProductLabel }`, and a calculation that joins sku and name
- **WHEN** a client reads product 7 with sku `TV-55` and name `OLED`
- **THEN** the body holds `label: "TV-55 OLED"`

### Requirement: Clients cannot write computed fields
A create or update body that contains a computed field MUST be rejected with a 422 `readOnly` error on that field,
with the message `<Label> is calculated and cannot be set.`, and nothing is written. A `sets` entry whose target is a
computed field MUST be KARU808 at load.

#### Scenario: Body sets a computed field
- **WHEN** a client posts a Product with `premium: true`
- **THEN** the response is 422 with `{ "field": "premium", "code": "readOnly", "message": "Premium is calculated and cannot be set." }`

### Requirement: Fields not stored stay out of queries
A computed field that is not stored MUST NOT be used in a named query's `select`, `where` or `orderBy`, in
`readonlyWhen`, `availableWhen`, `userFilters`, grid columns or a view's `where` (KARU907). The data API MUST refuse
it as a sort or filter field. A stored computed field MAY be used in all of them.

#### Scenario: Query selects a field that is not stored
- **GIVEN** a query on Product with `select: [sku, label]`, where `label` is computed and not stored
- **WHEN** the model is loaded
- **THEN** loading fails with KARU907 at `label`, saying it is calculated on read and only stored fields can be queried

#### Scenario: Query filters on a stored field
- **GIVEN** a query `PremiumProducts` on Product with `where: { premium: true }`
- **WHEN** a client runs it after creating products priced `1299.00` and `99.00`
- **THEN** it returns only the product priced `1299.00`, on every provider

### Requirement: Stated staleness limits
A stored value SHALL change only when its own record is saved. A change to a referenced record, or to an entity named
in the contract's `reads`, MUST NOT recalculate it. Rows that exist when a stored field is added MUST keep NULL until
they are next saved.

#### Scenario: Referenced record changes
- **GIVEN** a stored value on Product calculated from its brand's display text
- **WHEN** the brand is renamed
- **THEN** the product's stored value is unchanged until the product is saved again

#### Scenario: Existing rows after the migration
- **GIVEN** products created before `premium` was added, and the alter migration applied
- **WHEN** a client reads one of them
- **THEN** `premium` is null, and after an update of that product it holds the calculated value

### Requirement: Calculated results fit the field
A calculation result MUST fit its field: a decimal within the field's precision and scale, and a value of the field's
type. A result that does not fit is an extension failure, and nothing is written.

#### Scenario: Too many decimals
- **GIVEN** a stored decimal field with scale 2 and a calculation that returns `1.005`
- **WHEN** a client saves the record
- **THEN** the response is a 500 `extensionFailed`, and nothing is written
