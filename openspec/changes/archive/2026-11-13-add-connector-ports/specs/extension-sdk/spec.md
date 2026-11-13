## ADDED Requirements

### Requirement: Handler context
A command handler SHALL be able to receive a context next to its record and input: the request id and the port
clients of the ports its contract uses. A handler that overrides only the record-and-input form keeps working. A
handler class that overrides neither form MUST be KARU920 at its source.

#### Scenario: Context form
- **GIVEN** a class deriving from the command handler base that overrides the form with a context
- **WHEN** its command runs
- **THEN** the handler receives the request id and can get the client of each port its contract uses

#### Scenario: Existing handler unchanged
- **GIVEN** the sample's `ApplyPriceChange`, which overrides the record-and-input form only
- **WHEN** `Catalogue.RepriceProduct` runs with percent `10` on a product priced `100.00`
- **THEN** it returns one change, price `110.00`, as before

#### Scenario: Neither form overridden
- **GIVEN** a class with the attribute `Catalogue.ApplyPriceChange` deriving from the command handler base and overriding no `Handle` method
- **WHEN** `karu validate` runs
- **THEN** it reports KARU920 at the class, saying it must override one `Handle` method

### Requirement: Port client API
A port client SHALL call an operation by name with input values by field name (unset fields are null) and return the
output values, read by field name and type like record values; a value field reads as a value record. An unknown field
MUST throw the record API's did-you-mean error. A failed call throws a port failure naming the port and operation.

#### Scenario: Read the output
- **WHEN** a handler calls `Verify` with `{ taxNumber: "de 123 456 789", country: "DE" }` and the adapter answers valid true and taxNumber `DE123456789`
- **THEN** the output reads valid as true and taxNumber as `DE123456789`

#### Scenario: Misspelt output field
- **WHEN** the handler reads `taxNumbr` from the output
- **THEN** it throws asking "did you mean 'taxNumber'?"

### Requirement: Port adapter base
An adapter SHALL derive from the SDK's port adapter base, declare each setting it needs by key with an attribute, and
implement each operation as a public method taking its input type and the call context and returning a task of its
output type. The call context holds the port and operation names, the request id, the idempotency key, the declared
settings, an HTTP client with the binding's timeout and a cancellation token.

#### Scenario: Fake adapter
- **GIVEN** `FakeTaxRegistry` with a method `Verify(TaxNumberQuery input, PortCallContext context)` returning a task of `TaxNumberCheck`
- **WHEN** it is called with taxNumber `de 123 456 789` and country `DE`
- **THEN** it answers valid true and taxNumber `DE123456789` without using the HTTP client

#### Scenario: Cancellation on timeout
- **WHEN** a call outlasts the binding's timeout
- **THEN** the context's cancellation token is cancelled and the HTTP client's requests are cancelled

### Requirement: Typed handler bases with ports
For a command handler contract that declares `uses`, the generated typed base SHALL take the context next to the
typed record and input. For a contract without `uses` the generated source MUST stay byte-identical to before.

#### Scenario: Typed handler with a port
- **GIVEN** `CheckTaxNumber: { kind: commandHandler, input: Customer, uses: [TaxRegistry] }` and the command `VerifyTaxNumber`
- **WHEN** the extension project builds
- **THEN** the generated `CheckTaxNumberCommandHandler` has an abstract `Handle(Customer record, VerifyTaxNumberInput input, HandlerContext context)`

#### Scenario: Handlers without ports unchanged
- **WHEN** the generator runs on a model whose handlers declare no `uses`
- **THEN** the generated sources equal the committed goldens

### Requirement: Test helpers with fake ports
The test helpers SHALL run a handler with fake port clients given by port name. A fake answers each operation with
values a test supplies, records its calls, and checks input and output against the declared types as the runtime
does. The helpers SHALL also build a client that runs a real adapter with given settings, timeout and HTTP client.

#### Scenario: Handler test with a fake port
- **GIVEN** the sample model, the customers extension assembly and a fake `Customers.TaxRegistry` answering `Verify` with valid true and taxNumber `DE123456789`
- **WHEN** a test handles `Customers.VerifyTaxNumber` on a customer with taxNumber `de 123 456 789`
- **THEN** the helper returns one change, taxNumber `DE123456789`, and the fake recorded one call with country `DE`

#### Scenario: Fake answers a wrong type
- **GIVEN** a fake whose `Verify` answer sets valid to the string `yes`
- **WHEN** the handler calls it
- **THEN** the helper fails with the same type message as the runtime

#### Scenario: Real adapter against a stub server
- **GIVEN** `HttpTaxRegistry`, settings baseUrl of a local stub server and apiKey `test-key`, and a timeout of 2 seconds
- **WHEN** a test calls `Verify` through the helper's adapter client
- **THEN** the stub receives a POST with the bearer key, the idempotency key header and the input JSON, and the client returns the stub's answer
