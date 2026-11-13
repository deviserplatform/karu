# connector-settings Specification

## Purpose

Defines how infrastructure files name configuration values and secrets without holding them (pilot-model question
11): a lookup by name, resolved by the runtime at startup, never shown anywhere, so models can be committed and moved
between environments unchanged.

## ADDED Requirements

### Requirement: Setting and secret references
A value in a binding's `settings`, keyed by camelCase name, SHALL be exactly one of `{ setting: <Name> }`, a .NET
configuration key (segments of letters, digits and `_` starting with a letter, joined by `:`), or `{ secret: <NAME> }`,
an environment variable name (`A-Z`, digits, `_`, starting with a letter). Literals, both keys at once and any other
key MUST be schema errors.

#### Scenario: Both forms load
- **GIVEN** `settings: { baseUrl: { setting: "TaxRegistry:BaseUrl" }, apiKey: { secret: TAX_REGISTRY_API_KEY } }`
- **WHEN** the model is loaded and the metamodel built
- **THEN** `baseUrl` reads the configuration key `TaxRegistry:BaseUrl` and `apiKey` reads the secret `TAX_REGISTRY_API_KEY`

#### Scenario: Literal value
- **GIVEN** `settings: { baseUrl: https://registry.example }`
- **WHEN** the model is loaded
- **THEN** loading fails with a schema error at the value, saying a setting is `{ setting: Name }` or `{ secret: NAME }`

#### Scenario: Lowercase secret name
- **GIVEN** `{ secret: taxKey }`
- **WHEN** the model is loaded
- **THEN** loading fails with a schema error at `taxKey` naming the pattern of environment variable names

#### Scenario: Both keys
- **GIVEN** `{ setting: "A:B", secret: A_B }`
- **WHEN** the model is loaded
- **THEN** loading fails with a schema error at the value, saying exactly one of setting and secret is given

### Requirement: Validation checks syntax only
`karu validate`, `karu ui` and the migration commands SHALL NOT read configuration, environment variables or user
secrets for settings. A model whose values are not set anywhere MUST validate as cleanly as one whose values are set.

#### Scenario: Nothing set
- **GIVEN** a model with a secret reference `TAX_REGISTRY_API_KEY` and no such environment variable
- **WHEN** `karu validate` runs
- **THEN** it reports no diagnostic about the secret

### Requirement: Values resolved at startup
At startup the runtime SHALL resolve each setting that a bound adapter declares it needs: a `setting` from the host's
.NET configuration (command line, environment variables, app settings, and user secrets in Development), a `secret`
from the environment variable and, in Development only, from the user secrets store `karu-<app name>`. Empty counts
as missing. Settings the adapter does not declare are not read.

#### Scenario: Secret from the environment
- **GIVEN** the sample bound to `HttpTaxRegistry` and the environment variables `TAX_REGISTRY_API_KEY` and `TaxRegistry__BaseUrl` set
- **WHEN** the runtime starts in Production
- **THEN** it starts and the adapter reads both values from its settings

#### Scenario: Secret from user secrets in Development
- **GIVEN** `TAX_REGISTRY_API_KEY` set in the user secrets store `karu-backoffice` and not in the environment
- **WHEN** the runtime starts in Development
- **THEN** the adapter reads the value from user secrets

#### Scenario: User secrets ignored outside Development
- **GIVEN** the same user secret and no environment variable
- **WHEN** the runtime starts in Production
- **THEN** startup fails with KARU709 for `TAX_REGISTRY_API_KEY`

#### Scenario: Fake adapter needs nothing
- **GIVEN** the sample bound to `FakeTaxRegistry` with the same `settings` block and no value set
- **WHEN** the runtime starts in Development
- **THEN** it starts without reading either setting

### Requirement: Missing values stop startup
When a needed value is missing the runtime MUST refuse to start (exit 2) before any migration runs, printing one
KARU709 diagnostic per missing value at its reference in `infra/connectors.yaml`, naming the port, the setting key and
the configuration key or variable, and how to set it. All missing values are reported at once.

#### Scenario: Missing secret
- **GIVEN** the sample bound to `HttpTaxRegistry`, `TaxRegistry__BaseUrl` set and `TAX_REGISTRY_API_KEY` not set
- **WHEN** the runtime starts in Production
- **THEN** it exits 2 and prints KARU709 at the `secret` reference, saying `Customers.TaxRegistry` needs `apiKey` from the environment variable `TAX_REGISTRY_API_KEY`, which is not set

#### Scenario: Both missing
- **GIVEN** neither value set
- **WHEN** the runtime starts in Production
- **THEN** it exits 2 with two KARU709 diagnostics, for `baseUrl` and `apiKey`, in file order

### Requirement: Values are never shown
Resolved values MUST NOT appear in log lines, error responses, diagnostics, exception texts the platform writes,
metadata, `karu ui` output or the audit trail. Before an adapter's failure text is logged, every resolved value of 4
or more characters SHALL be replaced by `***`. The settings object an adapter receives prints names only.

#### Scenario: Adapter error echoes the secret
- **GIVEN** `TAX_REGISTRY_API_KEY` set to `k-7f3c9a` and an adapter that throws an exception whose message contains it
- **WHEN** a command whose handler calls the port runs
- **THEN** the 502 body and every captured log line contain no `k-7f3c9a`, and the log line shows `***` in its place

#### Scenario: Metadata and karu ui
- **GIVEN** a model with bindings and every value set in the environment
- **WHEN** `/api/metadata` is read for every role and `karu ui` runs
- **THEN** neither output contains a setting key, a secret name, an adapter name or any value

#### Scenario: Settings printed
- **WHEN** an adapter formats its settings object as a string
- **THEN** the text lists `baseUrl` and `apiKey` and no value

### Requirement: Adapters read only their declared settings
An adapter SHALL receive the resolved values of the settings it declares, by setting key. Reading a key it did not
declare MUST throw, naming the declared keys, and the port call fails.

#### Scenario: Undeclared key
- **GIVEN** an adapter declaring `apiKey` that reads `baseUrl`
- **WHEN** a handler calls it
- **THEN** the port call fails and the log names `baseUrl` as not declared by the adapter
