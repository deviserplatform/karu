# Spec Delta

## ADDED Requirements

### Requirement: Record key type in the SDK
The SDK SHALL provide a dependency-free record key type with the canonical text, parsing and composite form of the
record-keys capability. It SHALL convert implicitly from a 64-bit integer, and to one, the latter throwing for a key
that is not a single integer. Two keys are equal when their part types and canonical texts are equal.

#### Scenario: From and to long
- **WHEN** an extension assigns `7L` to a record key and the key back to a `long`
- **THEN** the key's text is `7` and the `long` is 7

#### Scenario: Uuid key to long
- **WHEN** an extension converts a uuid key to `long`
- **THEN** an `InvalidCastException` names the key type uuid

#### Scenario: Composite key built from parts
- **WHEN** an extension builds a key from the parts `"A,B"` and `1`
- **THEN** its text is `A%2CB,1`

### Requirement: Record keys on records, events and handler data
An entity record SHALL expose `Key`, an event record `SourceKey`, a reference `Key` and a job row `Key`. Handler data
SHALL run a command on a record key and create a record returning its key. The existing `long` members and overloads
SHALL keep working for integer keys; reading a `long` id of a non-integer record MUST throw naming `Key`.

#### Scenario: Existing handler unchanged
- **GIVEN** the backoffice sample extensions, which use `long` ids, `SourceId` and `Run(string, long)`
- **WHEN** the solution is built and the sample tests run
- **THEN** they compile without change and pass

#### Scenario: Handler on a uuid entity
- **GIVEN** a handler on a uuid-keyed entity that creates a related record and runs a command on it
- **WHEN** the command runs
- **THEN** `Create` returns the new record's uuid key, `Run` with that key runs the command, and the event the command emits has `SourceKey` equal to that key

#### Scenario: Long id of a string record
- **WHEN** an extension reads `Id` of a record whose key is the string `EU/WEST`
- **THEN** an `InvalidOperationException` says the key is not an integer and names `Key`

### Requirement: Record keys in the JSON wire format
In the wire format between Karu and extensions, a record id, a reference id, an event source id and a job row id
SHALL follow the JSON key rule: a number for an integer key, a string for a uuid or string key. Wire messages of
integer-keyed records MUST stay byte-identical.

#### Scenario: Integer wire unchanged
- **GIVEN** a handler invocation on Product 7
- **WHEN** the request is serialized
- **THEN** it is byte-identical to before this change

#### Scenario: String key on the wire
- **GIVEN** a handler invocation on territory `EU/WEST`
- **WHEN** the extension reads the record
- **THEN** `Key` is `EU/WEST` and a reference to a uuid shipper has `Key` equal to its uuid

### Requirement: Typed views expose the key
Every generated entity view SHALL expose `Key`, unless a field of the entity already generates a property named `Key`. A view of an integer-keyed entity SHALL keep `Id` as `long?`. Generated
handler data calls SHALL take and return `RecordKey` for an entity whose key is not an integer, and a reference write
value SHALL be `RecordKey` when its target's key is not an integer; integer targets keep `long`.

#### Scenario: Uuid entity view
- **GIVEN** `Shipper` with `id: uuid` and `Territory` with `shipper: { ref: Shipper }` in a model compiled by the generator
- **WHEN** an extension uses the generated `Territory` view and the typed create of a `Territory`
- **THEN** `Key` returns the territory's key, the typed create takes the shipper reference as a `RecordKey`, and the solution builds

#### Scenario: Compiler and runtime agree on ids
- **GIVEN** a model with each `id:` form
- **WHEN** the generator's projection and the runtime metamodel read it
- **THEN** both give every entity the same key type and assignment

#### Scenario: Field named key
- **GIVEN** an entity with a field `key: string`
- **WHEN** the generator runs
- **THEN** the view's `Key` property is that field, no record-key `Key` is generated, and there is no diagnostic
