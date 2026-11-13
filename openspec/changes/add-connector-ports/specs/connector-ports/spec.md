# connector-ports Specification

## Purpose

Lets a command handler call an outside service through a named port declared in the application model and bound to
a C# adapter in the infrastructure model (ADR-0026), with every mismatch between YAML and code found at load and
every outside call inside the command's transaction.

## ADDED Requirements

### Requirement: Port declarations
A feature MAY declare `ports`, keyed by PascalCase name. Each port SHALL declare `kind: connector` and at least one
entry in `operations`, keyed by PascalCase name, each with optional `input` and `output` maps from camelCase field
names to a type. A missing `input` or `output` means no fields. Port names MUST be unique among the feature's element
names (KARU505); casing errors use KARU305.

#### Scenario: Sample port loads
- **GIVEN** `ports: { TaxRegistry: { kind: connector, operations: { Verify: { input: { taxNumber: string, country: string }, output: { valid: bool, taxNumber: string } } } } }` in the customers feature
- **WHEN** the model is loaded and the metamodel built
- **THEN** feature `customers` holds port `Customers.TaxRegistry` with operation `Verify`, input fields taxNumber and country (string) and output fields valid (bool) and taxNumber (string), in declaration order

#### Scenario: Port without operations
- **GIVEN** a port `{ kind: connector, operations: {} }`
- **WHEN** the model is loaded
- **THEN** loading fails with a schema error at `operations`

#### Scenario: Other port kind
- **GIVEN** a port `{ kind: dataProvider, operations: { Read: {} } }`
- **WHEN** the model is loaded
- **THEN** loading fails with a schema error at `dataProvider` listing `connector`

#### Scenario: Port named like an entity
- **GIVEN** a feature with an entity `Customer` and a port `Customer`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU505 at the port name

### Requirement: Port field types
A port field type SHALL be `string`, `int`, `decimal`, `bool`, `date`, `datetime`, or a value object: `Name` of the
own feature or `Feature.Name` of another. Any other type, including an entity, an enum or a reference, MUST be
KARU929 at the type, with a did-you-mean hint when a close value object name exists.

#### Scenario: Value object of another feature
- **GIVEN** an orders port operation with `input: { shipTo: Customers.Address }` and the customers value object `Address`
- **WHEN** the metamodel is built
- **THEN** the field `shipTo` has the value object `Customers.Address` with its parts line1, line2, city, postalCode and country

#### Scenario: Misspelt value object
- **GIVEN** `input: { shipTo: Adress }` in the customers feature
- **WHEN** the model is loaded
- **THEN** loading fails with KARU929 at `Adress` asking "did you mean 'Address'?"

#### Scenario: Entity as a port type
- **GIVEN** `output: { customer: Customer }` where `Customer` is an entity
- **WHEN** the model is loaded
- **THEN** loading fails with KARU929 at `Customer`, saying port fields take scalar types and value objects only

### Requirement: Command handlers declare the ports they use
A `commandHandler` contract MAY declare `uses`, a non-empty list of port names: `Port` of the own feature or
`Feature.Port` of another (ADR-0015). Each name MUST resolve to a declared port and appear once; otherwise loading
fails with KARU930 at the item, with a did-you-mean hint or a hint to qualify a port of another feature.

#### Scenario: Handler uses its feature's port
- **GIVEN** `contracts: { CheckTaxNumber: { kind: commandHandler, input: Customer, uses: [TaxRegistry] } }`
- **WHEN** the metamodel is built
- **THEN** `Customers.CheckTaxNumber` uses `Customers.TaxRegistry`

#### Scenario: Port of another feature
- **GIVEN** a catalogue handler with `uses: [TaxRegistry]` and the port declared in customers only
- **WHEN** the model is loaded
- **THEN** loading fails with KARU930 at `TaxRegistry`, saying no port `Catalogue.TaxRegistry` exists and suggesting `Customers.TaxRegistry`

#### Scenario: Port listed twice
- **GIVEN** `uses: [TaxRegistry, Customers.TaxRegistry]` in the customers feature
- **WHEN** the model is loaded
- **THEN** loading fails with KARU930 at the second item, saying the port is listed twice

### Requirement: Only command handlers use ports
`uses` on a contract of any other kind MUST be KARU930 at `uses`. For an event handler the message SHALL say that
event handlers run inside the command's transaction and make no outside calls (ADR-0028), and that outside effects
go to notifications or a command.

#### Scenario: Event handler with uses
- **GIVEN** `{ kind: eventHandler, event: ProductRepriced, uses: [TaxRegistry] }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU930 at `uses`, naming ADR-0028

#### Scenario: Calculation with uses
- **GIVEN** `{ kind: calculation, input: Customer, output: bool, uses: [TaxRegistry] }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU930 at `uses`, saying only command handlers use ports

### Requirement: Connector binding file
A model MAY have `infra/connectors.yaml` with `bindings` keyed by qualified port name (`Feature.Port`), each declaring
`adapter` (a PascalCase class name) and optionally `settings` and `timeout`. The file names only ports; feature files
never name adapters, settings or secrets. A binding of a port the model does not declare MUST be KARU708 at its key.

#### Scenario: Sample binding loads
- **GIVEN** `bindings: { Customers.TaxRegistry: { adapter: FakeTaxRegistry, timeout: PT5S, settings: { baseUrl: { setting: "TaxRegistry:BaseUrl" }, apiKey: { secret: TAX_REGISTRY_API_KEY } } } }`
- **WHEN** the model is loaded and the metamodel built
- **THEN** the connector binding binds `Customers.TaxRegistry` to `FakeTaxRegistry` with a 5 second timeout and the two setting references, and the application model holds no binding

#### Scenario: Binding of an unknown port
- **GIVEN** a binding key `Customers.TaxRegistri`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU708 at the key asking "did you mean 'Customers.TaxRegistry'?"

#### Scenario: Unqualified binding key
- **GIVEN** a binding key `TaxRegistry`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU708 at the key, saying binding keys are written `Feature.Port` and suggesting `Customers.TaxRegistry`

### Requirement: Used ports are bound
Every port named in some contract's `uses` SHALL have a binding. A used port without one, also when
`infra/connectors.yaml` does not exist, MUST be KARU708 at the `uses` item, naming the port and the file to bind it
in. A declared port that no contract uses MAY stay unbound.

#### Scenario: Used port without binding
- **GIVEN** `CheckTaxNumber` with `uses: [TaxRegistry]` and no `infra/connectors.yaml`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU708 at `TaxRegistry` in the customers feature file, saying `Customers.TaxRegistry` is not bound in `infra/connectors.yaml`

#### Scenario: Unused port without binding
- **GIVEN** a declared port that no contract uses and no binding for it
- **WHEN** the model is loaded
- **THEN** loading succeeds with no diagnostic for the port

### Requirement: Binding timeout
`timeout` SHALL be an ISO 8601 duration of seconds (`PT5S`, `PT1.5S`) from 1 to 30 seconds; without it the timeout is
5 seconds. Any other value MUST be KARU708 at the value. The timeout bounds each port call as a whole and the
adapter's HTTP client.

#### Scenario: Timeout too long
- **GIVEN** `timeout: PT2M`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU708 at `PT2M`, saying a port timeout is 1 to 30 seconds because the call holds the command's transaction

#### Scenario: Default timeout
- **GIVEN** a binding without `timeout`
- **WHEN** the metamodel is built
- **THEN** the binding's timeout is 5 seconds

### Requirement: Adapters matched at load
Each binding's `adapter` SHALL name exactly one public, non-abstract class with a public parameterless constructor in
the model's extension projects that derives from the SDK's port adapter base. Every setting the class declares it
needs MUST be in the binding's `settings`. Violations are KARU931 at the `adapter` value (or at the binding).

#### Scenario: Missing adapter
- **GIVEN** `adapter: FakeTaxRegistri` and a class `FakeTaxRegistry`
- **WHEN** `karu validate` runs
- **THEN** it reports KARU931 at `FakeTaxRegistri` in `infra/connectors.yaml` asking "did you mean 'FakeTaxRegistry'?" and exits 1

#### Scenario: Adapter needs a setting the binding lacks
- **GIVEN** `HttpTaxRegistry` declaring the settings `baseUrl` and `apiKey`, bound with `settings: { baseUrl: { setting: "TaxRegistry:BaseUrl" } }`
- **WHEN** `karu validate` runs
- **THEN** it reports KARU931 at the binding, saying `HttpTaxRegistry` needs the setting `apiKey`

#### Scenario: Two classes with the adapter's name
- **GIVEN** classes named `FakeTaxRegistry` in two extension projects
- **WHEN** `karu validate` runs
- **THEN** it reports KARU931 naming both projects

### Requirement: Adapter operations match the port
For each operation of the bound port the adapter SHALL have one public method of that name taking the input type and
the call context and returning a task of the output type. The input and output types' public properties MUST match
the declared fields by name and type, value objects by their parts. A mismatch MUST be KARU932 at the class's source.

#### Scenario: Missing operation
- **GIVEN** a port with operations `Verify` and `Lookup` and an adapter with a `Verify` method only
- **WHEN** `karu validate` runs
- **THEN** it reports KARU932 at the adapter class, saying it has no method for operation `Lookup`

#### Scenario: Output type differs
- **GIVEN** the operation output `{ valid: bool, taxNumber: string }` and an adapter output type whose `Valid` property is a string
- **WHEN** `karu validate` runs
- **THEN** it reports KARU932 at the adapter class, saying output field `valid` is bool but `Valid` is String

#### Scenario: Extra input property
- **GIVEN** an adapter input type with a property `Region` that the operation's input does not declare
- **WHEN** `karu validate` runs
- **THEN** it reports KARU932 naming `Region` and listing the declared input fields taxNumber and country

### Requirement: Validate and startup check ports
`karu validate` SHALL report KARU708, KARU929, KARU930, KARU931 and KARU932 with the model's other diagnostics, in the
existing order, and needs no setting or secret value. The runtime SHALL report the same at startup and refuse to start
(exit 2) on any error. A model without ports and bindings loads and runs as before.

#### Scenario: Runtime refuses an unbound port
- **GIVEN** a model whose handler uses a port that `infra/connectors.yaml` does not bind
- **WHEN** the runtime starts
- **THEN** it exits 2 and prints the KARU708 diagnostic and the line saying to fix the model

#### Scenario: Validate without values
- **GIVEN** the sample bound to `HttpTaxRegistry` and no configuration or environment value for its settings
- **WHEN** `karu validate samples/backoffice` runs
- **THEN** it prints `model is valid` and exits 0

### Requirement: Handlers reach ports by name
A command handler SHALL get a port client by the name it lists in `uses` (or its qualified form). It never receives
the adapter. Asking for a port the contract does not use, or calling an operation the port does not declare, MUST be
an extension failure (500 `extensionFailed`) and roll the command back.

#### Scenario: Handler calls its port
- **GIVEN** `VerifyTaxNumber` with handler `CheckTaxNumber` using `TaxRegistry`, bound to `FakeTaxRegistry`
- **WHEN** a permitted caller runs it on a business customer with taxNumber `de 123 456 789` and billing country `DE`
- **THEN** the handler's client calls `Verify` with taxNumber `de 123 456 789` and country `DE`, the response is 200, and the stored taxNumber is `DE123456789`

#### Scenario: Port the contract does not use
- **GIVEN** a handler that asks its context for port `PaymentGateway`, which its contract does not list
- **WHEN** its command runs
- **THEN** the response is 500 `extensionFailed`, nothing is written, and the log names the handler and the port

### Requirement: Port values are checked
A port call SHALL convert the input to JSON by the operation's declared input types before the adapter runs, and the
adapter's output by the declared output types before the handler sees it. A value the declared type cannot hold, or
an unknown field, MUST be an extension failure. Every field may be null.

#### Scenario: Handler passes a wrong type
- **GIVEN** a handler that calls `Verify` with country `49`, an int
- **WHEN** its command runs
- **THEN** the response is 500 `extensionFailed`, the adapter is not called, and nothing is written

#### Scenario: Adapter output in UTC only
- **GIVEN** an operation output `{ checkedAt: datetime }` and an adapter returning a local, non-UTC time
- **WHEN** the handler calls it
- **THEN** the call is an extension failure naming the field `checkedAt`

### Requirement: Port calls run in the command's transaction
A port call SHALL run while the command's transaction is open, after the handler starts and before the write. When
the handler refuses, a later step fails, or the commit fails, the command MUST roll back. An outside effect that
succeeded before a rollback is not undone; this limit SHALL be documented, with the outbox as the exit.

#### Scenario: Rule fails after the port call
- **GIVEN** a handler that calls its port and then sets a field so that an entity rule fails
- **WHEN** its command runs
- **THEN** the response is 422 with the rule error, nothing is written, and the adapter's call is still recorded by the adapter

#### Scenario: Handler refuses after the port answered
- **GIVEN** `FakeTaxRegistry` answering valid false for taxNumber `XX1`
- **WHEN** `VerifyTaxNumber` runs on a customer with that tax number
- **THEN** the response is 422 with `{ "field": "taxNumber", "code": "handler", "message": "The tax registry does not know this tax number." }` and the customer is unchanged

### Requirement: Port failures
An adapter that throws, or a call that exceeds the binding's timeout, SHALL fail the port call. The handler MAY catch
the failure and refuse; otherwise the command rolls back and answers 502 with one error, field null, code
`portFailed` and `The outside service <Port> failed; nothing was saved.` The adapter's text is logged, redacted, and
never sent.

#### Scenario: Slow adapter
- **GIVEN** a binding with `timeout: PT1S` and an adapter that answers after 3 seconds
- **WHEN** a command whose handler calls it runs
- **THEN** within about 1 second the response is 502 `portFailed` naming the port, and nothing is written

#### Scenario: Throwing adapter
- **GIVEN** an adapter that throws `InvalidOperationException("registry down")`
- **WHEN** a command whose handler calls it runs
- **THEN** the response is 502 `portFailed`, the body does not contain `registry down`, and the log line names the port, operation, request id and `InvalidOperationException: registry down`

#### Scenario: Handler turns a failure into a refusal
- **GIVEN** a handler that catches the port failure and refuses with `Fail(null, "The tax registry is not reachable; try again later.")`
- **WHEN** the adapter times out
- **THEN** the response is 422 with that message and code `handler`

### Requirement: Request id and idempotency key
Each root write (a record or command request, an approval decision) SHALL get a new request id, shared by every
nested write in it. An adapter SHALL receive it and an idempotency key unique to each port call of the request, to
send to the service; an adapter's own retry of a call reuses the key. The platform never retries a port call.

#### Scenario: Two calls in one request
- **GIVEN** a handler that calls `Verify` twice in one command run
- **WHEN** the command runs
- **THEN** the adapter sees the same request id twice and two different idempotency keys, each starting with the request id

#### Scenario: Two requests
- **WHEN** the same command runs twice
- **THEN** the adapter sees two different request ids

### Requirement: No port calls from subscriber writes
A port call made while handling a write that an event subscriber returned (a `run` of a custom command) MUST be an
extension failure naming the subscriber, and roll everything back (ADR-0028). Commands run by an approval completion
and nested writes of the command itself MAY call ports.

#### Scenario: Subscriber runs a command that calls a port
- **GIVEN** a subscriber that returns a run of a command whose handler calls a port
- **WHEN** the emitting command runs
- **THEN** the response is 500 `extensionFailed`, the adapter is not called, nothing is written, and the log names the subscriber and ADR-0028

### Requirement: Same port behaviour on every provider
Port calls, rollbacks and failure answers SHALL behave the same on SQLite and PostgreSQL.

#### Scenario: Rollback on PostgreSQL
- **GIVEN** the PostgreSQL data source and an adapter that times out
- **WHEN** a command whose handler calls it runs
- **THEN** the response is 502 `portFailed` and the record is unchanged, as on SQLite
