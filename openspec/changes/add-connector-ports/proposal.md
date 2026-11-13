# Proposal: add-connector-ports

## Why

A command handler sometimes has to call an outside service, and the pilot's orders and returns features need one
(a shipping carrier, a payment gateway). ADR-0026 decides the shape: the application model declares a named port with
its operations, the infrastructure model binds it to a C# adapter, and the handler gets the port's client by name.
Nothing of it exists yet, and every later Phase 4 integration (OIDC client secrets, external channels) needs the
settings and secrets syntax that pilot-model question 11 left open. Phase 4 stage 4.1 builds both.

## What Changes

- **`ports:` (application model).** A feature declares named ports of `kind: connector`, each with `operations`
  whose `input` and `output` map field names to a type: `string`, `int`, `decimal`, `bool`, `date`, `datetime`, or a
  value object (`Address`, or `Feature.Address` across features). Values are JSON-serialisable (ADR-0005). Port names
  are unique among the feature's element names (ADR-0015). Checked at load (new code KARU929).
- **`uses:` on command handler contracts.** `contracts: { CheckTaxNumber: { kind: commandHandler, input: Customer,
  uses: [TaxRegistry] } }`; a port of another feature is written `Feature.Port`. Unknown ports, duplicates and `uses`
  on any other contract kind are load errors (KARU930); an event handler is refused with a message citing ADR-0028.
- **`infra/connectors.yaml` (infrastructure model, new schema `schemas/connectors.schema.json`).** `bindings` keyed by
  qualified port name, each with `adapter` (a C# class in an extension project), optional `settings` and optional
  `timeout` (ISO 8601 duration, 1 to 30 seconds, default 5 seconds). Every port a handler uses must be bound; a binding
  of an unknown port is an error (KARU708). The infrastructure model names only ports.
- **Settings and secrets (settles pilot-model question 11).** A setting value is `{ setting: Name }` (read from .NET
  configuration) or `{ secret: NAME }` (read from an environment variable, and in Development also from the user
  secrets store `karu-<app name>`). Literals are refused. `karu validate` checks the syntax only. At startup the runtime
  resolves every setting the bound adapter needs; a missing one stops it (exit 2, new code KARU709 at the reference in
  `infra/connectors.yaml`), naming the setting and never a value. Values never appear in logs, errors, metadata,
  `karu ui` or the audit trail; adapter failure texts are redacted before they are logged.
- **Adapters (SDK and extension loading).** An adapter derives from the SDK's `PortAdapter`, declares the settings it
  needs (`[PortSetting("apiKey")]`), and has one method per operation taking and returning plain C# types whose
  properties match the declared fields. Load fails with file and line (new codes KARU931, KARU932) when an adapter class
  is missing, ambiguous or unusable, needs a setting the binding lacks, lacks an operation, or an operation's types
  differ. `karu validate` and the runtime report them.
- **Port client in handlers (SDK).** The command handler base gains a `Handle` overload with a `HandlerContext`, whose
  `Port(name)` returns the client of a port the contract uses; the handler never sees the adapter. A call converts the
  input through JSON, runs the adapter with an `HttpClient` that has the binding's timeout, and checks the output
  against the declared types. Typed generated handler bases take the context when the contract declares `uses`.
- **Transactions and failures (settled).** Port calls run inside the command's transaction; any failure rolls the
  command back. An outside effect that succeeded before a rollback is not undone: this is a stated limit, and the outbox
  (ADR-0028) is the exit. A timeout or adapter exception answers 502 with the new error code `portFailed` and a fixed
  message, unless the handler catches it and refuses (422 `handler`). Adapters get the command's request id and a
  per-call idempotency key to pass on. Event handlers make no port calls, and neither do writes that subscribers make.
- **Test helpers.** `ExtensionTestHost` runs a handler with fake port clients (`FakePort`) and can run a real adapter
  through the same conversion and checks as the runtime.
- **Sample.** The customers feature declares `TaxRegistry` (`Verify: { input: { taxNumber, country }, output:
  { valid, taxNumber } }`), a `VerifyTaxNumber` command whose handler `CheckTaxNumber` normalises a business customer's
  tax number or refuses it, a new extension project `Customers.Extensions` with `FakeTaxRegistry` (bound in
  `infra/connectors.yaml`, needs no setting) and `HttpTaxRegistry` (switch by changing the `adapter` line), and its
  tests, including the HTTP adapter against a local stub server. No application migration.
- No new NuGet or npm package. Not included: data providers (pilot Q1, Q23), the outbox, retries by the platform,
  client-supplied request ids, typed generated port clients, list-valued port fields, per-operation timeouts, ports
  in jobs (stage 4.2 decides), renderer changes.

## Capabilities

### New Capabilities

- `connector-ports`: port declarations, `uses` on command handlers, the connector binding file, adapter matching at
  load, the port client, port calls in the command's transaction, failures, request ids and idempotency keys.
- `connector-settings`: the `{ setting }` and `{ secret }` syntax, resolution at startup, the startup failure for a
  missing value, and the rule that values are never shown.

### Modified Capabilities

- `model-loading`: the model folder layout includes the optional `infra/connectors.yaml`, validated against its schema.
- `extension-sdk`: the handler context and port client, the adapter base, typed handler bases with the context, and
  test helpers with fake ports.

## Impact

Relies on ADR-0026 (ports in the application model, adapters bound in the infrastructure model), ADR-0005 (one
in-process invoker, JSON-serialisable contracts), ADR-0015 (qualified names, one namespace per feature), ADR-0028
(same-transaction subscribers make no outside calls; the outbox is the exit), ADR-0021 (both dialects) and ADR-0010
(startup refuses an invalid model). Settles pilot-model question 11 as decided in the Phase 4 plan.

Models touched: the application model (`ports`, `uses`) and the infrastructure model (`infra/connectors.yaml`). No
UI-model keyword, no platform table, no renderer change.

Affected code: `schemas/app.schema.json`, new `schemas/connectors.schema.json`; `src/Karu.Metamodel` (ports, uses,
connector binding); `src/Karu.Model` (loader, builder, rules, codes, extension loader); `src/Karu.Extensions.Sdk` (port
types, handler context); `src/Karu.Extensions` (adapter matcher, port gateway, setting resolver, invoker);
`src/Karu.Extensions.Generator` (typed handler with context); `src/Karu.Extensions.Testing` (fake ports);
`src/Karu.Data` (request ids, port failures in the write pipeline); `src/Karu.Runtime` (startup resolution, user
secrets, 502 mapping); `src/Karu.Cli` (`karu validate`); `samples/backoffice` (customers port, command, binding, new
extension projects); `web/e2e` (one smoke test); docs (ADR-0026 amendment, pilot-model README, pilot `connectors.yaml`,
runtime and SDK READMEs).
