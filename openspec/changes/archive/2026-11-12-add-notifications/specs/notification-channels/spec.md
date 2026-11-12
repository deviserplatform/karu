# notification-channels (delta)

## Purpose

Carries stored notifications to the places people read them: the infrastructure model binds channel names to adapters,
the Extension SDK defines the one channel contract adapters implement, the in-app channel is delivered when the
notification is stored, and every other channel is delivered after commit with retries.

## ADDED Requirements

### Requirement: Channel binding file
A model MAY have `infra/notifications.yaml` with `channels`, a map of camelCase channel names to `{ adapter: <Class> }`,
and `defaults: { channels: [...] }`. Unknown keys, including `settings`, MUST be positioned schema errors. Without the
file the binding SHALL be `inApp: { adapter: InAppChannel }` with defaults `[inApp]`.

#### Scenario: Sample binding
- **GIVEN** `channels: { inApp: { adapter: InAppChannel }, log: { adapter: LogChannel } }` and `defaults: { channels: [inApp, log] }`
- **WHEN** the model loads
- **THEN** it loads without errors and the infrastructure binding holds both channels and the defaults in file order

#### Scenario: No binding file
- **GIVEN** a model with a notification rule and no `infra/notifications.yaml`
- **WHEN** the model loads
- **THEN** the binding has the single channel `inApp` with adapter `InAppChannel` as its default

#### Scenario: Settings are not supported yet
- **GIVEN** a channel `{ adapter: SmtpChannel, settings: { host: smtp.local } }`
- **WHEN** the model loads
- **THEN** a schema error at `settings` lists the allowed key `adapter`

### Requirement: Binding checked at load
`defaults.channels` MUST be nonempty, without repeats, and name declared channels. Exactly one channel MUST bind
`InAppChannel` and it MUST be a default. These are KARU707 errors in `infra/notifications.yaml`. The application model
MUST NOT name a channel.

#### Scenario: Default names an unbound channel
- **GIVEN** `defaults: { channels: [inApp, email] }` and no channel `email`
- **WHEN** the model loads
- **THEN** KARU707 at `email` names the declared channels `inApp` and `log`

#### Scenario: In-app missing from the defaults
- **GIVEN** `defaults: { channels: [log] }`
- **WHEN** the model loads
- **THEN** KARU707 says the in-app channel `inApp` must be a default channel

### Requirement: Channel contract
The Extension SDK SHALL define one channel contract: given a message (channel name, notification id, definition, recipient
subject, display name and email, subject, body, message key and link) an adapter answers sent or failed with an error text. The
message and result MUST round-trip through JSON unchanged; an adapter exception SHALL count as failed.

#### Scenario: JSON round trip
- **GIVEN** a message for recipient `dev:manager.dev` with link `/catalogue/product/7` and a failed result `Mailbox full`
- **WHEN** both are written to JSON and read back
- **THEN** every property is equal

#### Scenario: Throwing adapter
- **GIVEN** an adapter that throws `TimeoutException("smtp")`
- **WHEN** the platform sends through it
- **THEN** the outcome is failed with error text naming `TimeoutException` and `smtp`, without a stack trace

### Requirement: Adapters from extension projects
An `adapter` SHALL name a built-in adapter (`InAppChannel`, `LogChannel`) or a non-abstract class with a public
parameterless constructor implementing the channel contract in the model's extension projects, by simple class name.
A missing, ambiguous or abstract class, or one that reuses a built-in name, MUST be a KARU928 error at the adapter.

#### Scenario: Fixture adapter
- **GIVEN** an extension project with class `CapturingChannel` implementing the contract and a channel `capture: { adapter: CapturingChannel }`
- **WHEN** `karu validate` runs on the model
- **THEN** it exits 0 and the runtime delivers `capture` deliveries through that class

#### Scenario: Missing adapter
- **GIVEN** a channel `email: { adapter: SmtpChannel }` and no such class
- **WHEN** `karu validate` runs
- **THEN** it fails with KARU928 at `SmtpChannel` in `infra/notifications.yaml`

### Requirement: Delivery rows
Each stored notification SHALL get one delivery row per default channel, in the notification's transaction. The row of
the `InAppChannel` channel SHALL be `Sent` at insert with one attempt and `sent_at` equal to the creation time; every
other row SHALL start `Pending` with no attempts.

#### Scenario: Sample deliveries
- **GIVEN** the sample binding with defaults `[inApp, log]`
- **WHEN** a notification is stored
- **THEN** it has an `inApp` delivery `Sent` and a `log` delivery `Pending`, both committed with the business change

### Requirement: Delivery after commit
Pending deliveries SHALL be sent only after their transaction commits, by an in-process worker that the committing
write wakes and that also polls. The business response MUST NOT wait for any adapter, and a failing or slow adapter
MUST NOT change or roll back the business change or its notification.

#### Scenario: Failing adapter
- **GIVEN** an adapter that always fails and a default channel bound to it
- **WHEN** manager.dev creates a product that fires a rule
- **THEN** the create answers 201, the product and notification are committed, and only the delivery row records the failure

#### Scenario: Rolled back before delivery
- **GIVEN** a capturing adapter and a command whose rule fired before a subscriber refused
- **WHEN** the command rolls back
- **THEN** the adapter is never called

### Requirement: Retries
Each send SHALL first claim the row so two workers never send it at once, then count the attempt. A failure SHALL store
the error text and retry after 30 s, 2 min, 10 min and 1 h; the fifth failure MUST mark the row `Failed`. A send SHALL
time out after 30 s. Pending rows SHALL resume after a restart.

#### Scenario: Recovers on the third attempt
- **GIVEN** an adapter that fails twice with `Unavailable`, then succeeds
- **WHEN** the worker runs at each due time
- **THEN** the row ends `Sent` with 3 attempts, a `sent_at`, and `last_error` `Unavailable` from the last failure

#### Scenario: Gives up
- **GIVEN** an adapter that always fails
- **WHEN** five attempts have failed
- **THEN** the row is `Failed` with 5 attempts and the last error, and it is never sent again

#### Scenario: Two workers
- **GIVEN** two runtime instances sharing a database and one due Pending row
- **WHEN** both workers run at the same time
- **THEN** the adapter is called once for that attempt

### Requirement: Unbound channel at delivery
A Pending row whose channel is no longer bound in the running model SHALL be marked `Failed` with the error
`Channel '<name>' is not bound in infra/notifications.yaml.` without calling any adapter.

#### Scenario: Channel removed
- **GIVEN** Pending `log` deliveries and a new model whose binding has no `log`
- **WHEN** the worker runs
- **THEN** those rows are `Failed` with that error and their notifications still show in My notifications

### Requirement: Log channel
`LogChannel` SHALL write one Information entry per delivery to the runtime log under category `Karu.Notifications`,
naming the notification id, definition, recipient subject and message text, and answer sent. The runtime MUST refuse to
start outside Development when a channel binds `LogChannel`.

#### Scenario: Development log
- **GIVEN** the sample in Development
- **WHEN** a product awaits approval
- **THEN** the log has an entry for each Manager recipient with the message text, and the `log` deliveries become `Sent`

#### Scenario: Production start
- **GIVEN** a model without `devIdentity` whose binding has `log: { adapter: LogChannel }`, and environment Production
- **WHEN** the runtime starts
- **THEN** it exits 2 saying `LogChannel` writes message texts to the log and runs only in Development

### Requirement: Same delivery on every provider
Delivery rows, claims, retries and final states SHALL behave the same on SQLite and PostgreSQL.

#### Scenario: PostgreSQL retries
- **GIVEN** `KARU_TEST_POSTGRES` set
- **WHEN** the retry, give-up and two-worker scenarios run on PostgreSQL
- **THEN** the rows end in the same states with the same attempt counts as on SQLite
