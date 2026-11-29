# Spec Delta: model-loading

## ADDED Requirements

### Requirement: Named field types
A feature application file MAY declare `types:`. Each entry is a PascalCase name with a built-in `type` and that type's constraints: `min`, `max`, `values`, `precision`, `scale`, and `default` for enums. A type MUST NOT declare a reference, a value object, another type or a per-field key (`required`, `unique`, `renamedFrom`, `computed`, `stored`, `requiredWhen`, `readonlyWhen`). The constraint rules of a long-form field SHALL apply to the type and be reported at the type. Within a feature, a type MUST NOT have the name of an entity or value object (KARU331).

#### Scenario: A type with an entity's name
- **GIVEN** a feature with the entity `Order` and the type `Order`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU331 at the type `Order`

### Requirement: Using a named type
A field MAY use a type with `type: <Name>` or `type: <Feature>.<Name>`. It then has every constraint of the type and MAY add per-field keys, narrow `min` or `max`, and choose another enum `default`. Declaring `values`, `precision` or `scale` at such a field, or a `min` below or a `max` above the type's, MUST be an error at that key (KARU330).

#### Scenario: A money type
- **GIVEN** `types: { Money: { type: decimal, precision: 12, scale: 2, min: 0 } }` and the field `total: { type: Money, required: true }`
- **WHEN** the model is loaded
- **THEN** loading succeeds and `total` is a required decimal with precision 12, scale 2 and minimum 0

#### Scenario: An enum type from another feature
- **GIVEN** the tax feature declares `TaxClass: { type: enum, values: [Standard, Reduced, Special], default: Standard }` and the sales field `taxClass: { type: Tax.TaxClass }`
- **WHEN** the model is loaded
- **THEN** loading succeeds and `taxClass` is an enum with those values and default

#### Scenario: Narrowing a bound
- **GIVEN** the type `Money` with `min: 0` and the field `price: { type: Money, min: 0.01 }`
- **WHEN** the model is loaded
- **THEN** loading succeeds and `price` has minimum 0.01

#### Scenario: Widening a bound
- **GIVEN** the type `Quantity: { type: int, min: 1, max: 1000 }` and the field `quantity: { type: Quantity, max: 5000 }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU330 at `max`, saying a field may only narrow the type's maximum of 1000

#### Scenario: Changing a fixed key
- **GIVEN** the type `Money` and the field `total: { type: Money, scale: 4 }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU330 at `scale`, saying the type `Money` fixes it

### Requirement: Short field syntax
A field, command input or value-object part MAY be written as a single name, `Name` or `Name?`. A built-in name (`string`, `int`, `decimal`, `bool`, `date`, `datetime`) SHALL mean `{ type: <name> }`. A type SHALL mean `{ type: <Name> }`, an entity `{ ref: <Name> }` and a value object `{ value: <Name> }`. Names resolve as references do: in the field's own feature, or as `Feature.Name`. A short field SHALL be required. A trailing `?` SHALL make it optional. The long form keeps its default `required: false`. A value-object part MUST name a built-in type or a type. A name that matches nothing MUST be an error at the name (KARU329), reported once.

#### Scenario: Short reference and value fields
- **GIVEN** the sales fields `customer: Customers.Customer`, `shipping: Customers.Address` and `order: Order?`
- **WHEN** the model is loaded
- **THEN** `customer` is a required reference to `Customers.Customer`, `shipping` a required value field of `Customers.Address`, and `order` an optional reference to `Sales.Order`

#### Scenario: Short scalar
- **GIVEN** `placedAt: datetime`
- **WHEN** the model is loaded
- **THEN** `placedAt` is a required datetime field

#### Scenario: Unknown name
- **GIVEN** `total: Mony` in a feature that declares the type `Money`
- **WHEN** the model is loaded
- **THEN** loading fails with exactly one error, KARU329 at `Mony`, suggesting `Money`

### Requirement: Short and typed fields equal the long form
Short and typed fields SHALL expand to the long form before every other model rule, so the metamodel and the migration snapshot equal those of the long form. Existing long-form models MUST load with the same meaning.

#### Scenario: Same snapshot as the long form
- **GIVEN** a model written with short and typed fields, and the same model written in long form
- **WHEN** both are loaded and their migration snapshots are built
- **THEN** the metamodels and the snapshots are equal

#### Scenario: Existing models unchanged
- **GIVEN** `samples/backoffice`, written in long form
- **WHEN** it is loaded and `karu migrations check` runs
- **THEN** loading succeeds and the check reports no changes
