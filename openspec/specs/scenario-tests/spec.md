# scenario-tests Specification

## Purpose
Let application authors specify executable examples as YAML data and verify real model behaviour through the normal engines in isolated SQLite databases.

## Requirements

### Requirement: Scenario document contract
A scenario file SHALL contain `scenarios`, a list of cases with `name`, optional `now`, `given`, `when` and `expect`. Names MUST be nonempty and unique within the file. `when` SHALL accept one step or a nonempty ordered list. The shared scenario JSON Schema MUST use ADR-0011's draft-07 subset. Unsupported keys, unsafe YAML and invalid shapes MUST fail with source positions.

#### Scenario: Single and multiple steps
- **GIVEN** a listed feature with its exact optional scenario filename
- **WHEN** one case uses a single step and another uses a step list
- **THEN** both load, their source positions survive, and their declaration order is retained

#### Scenario: Unsupported scenario constructs
- **GIVEN** a case with `results`, an empty step list, two action discriminators, no `as`, or both `as.user` and `as.role`
- **WHEN** it is validated
- **THEN** validation fails at the offending scenario node without making any application, UI or infrastructure keyword legal

#### Scenario: Shared schema contract
- **GIVEN** the shipped scenario schema and its documented editor mapping
- **WHEN** the schema-subset and embedded-resource checks run
- **THEN** the editor and CLI use the same schema file and no unsupported draft-07 keyword is present

### Requirement: Scenario name validation
Validation SHALL resolve every scenario entity, field, value part, child collection, command, command input, rule, approval step/state, dev user and role against its model context. Unqualified elements MUST resolve only in the owning feature; cross-feature names MUST use `Feature.Element`. Invalid semantic uses MUST report new code KARU328 with file, line and column. Validation MUST NOT run scenarios or resolve row values against a database.

#### Scenario: Unknown command
- **GIVEN** `command: PublshProduct` in a catalogue scenario
- **WHEN** `karu validate` runs
- **THEN** it exits 1 with KARU328 at that value, naming the missing command and suggesting PublishProduct

#### Scenario: Fields and inputs are contextual
- **GIVEN** a misspelled nested address part, unknown command input, wrong-kind rule name, undeclared role, or unknown dev user
- **WHEN** the document is validated
- **THEN** each error identifies that node and its expected context rather than treating arbitrary row maps as unvalidated data

#### Scenario: References across features
- **GIVEN** an orders scenario using `Customers.Customer` and an unqualified Customer absent from Orders
- **WHEN** it is validated
- **THEN** the qualified reference resolves and the unqualified one fails with a qualify-it hint

#### Scenario: Scenario dependencies are not application dependencies
- **GIVEN** scenarios that refer to other features in both directions
- **WHEN** their names resolve
- **THEN** scenario references do not add application feature dependency edges, schema fields or migration snapshot entries

### Requirement: Direct fixture insertion
`given` SHALL map entity names to row lists, inserting rows directly without permission checks, business rules, calculations, handlers, events, approvals, notifications or audit. Value objects and children MUST be nested under their owning row. Platform Approval and Notification rows and standalone child setup MUST be refused. Required storage values, types, uniqueness and database constraints MUST still hold; invalid setup MUST fail the scenario.

#### Scenario: Setup is not a create command
- **GIVEN** a valid stored Draft product fixture that would trigger an approval on normal creation
- **WHEN** its given rows are inserted
- **THEN** the product exists without an approval request, notification or audit entry, and no calculation or rule has run

#### Scenario: Nested aggregate setup
- **GIVEN** a Customer fixture with billing parts and two nested addresses
- **WHEN** setup runs
- **THEN** the root and its owned children are inserted with correct owner links in one setup transaction

#### Scenario: Forbidden platform fixtures
- **GIVEN** `Approval` or `Notification` under given, or CustomerAddress as a top-level given entity
- **WHEN** validation runs
- **THEN** KARU328 points to the invalid key, and approval setup directs the author to use when steps

### Requirement: Unique-value record resolution
References and step record selectors SHALL use a scalar target unique-field value, never a guessed generated id. Resolution MUST search type-compatible declared stored unique fields and require one distinct live target; zero or ambiguous matches MUST fail. Approval selectors MUST resolve within the owning feature's approval definitions for the named step and require one target and applicable request. Assertions MUST use the same reference-value convention.

#### Scenario: Several unique fields
- **GIVEN** Customer has unique number and email, and C-1 matches exactly one customer number
- **WHEN** a reference or step targets C-1
- **THEN** it resolves that live customer without requiring a preferred unique-field declaration

#### Scenario: Ambiguity is not first match
- **GIVEN** a selector matches one record's number and another's email, or an approval selector matches two eligible targets
- **WHEN** it is resolved
- **THEN** the scenario fails with the selector's file:line, expected one live target and the actual ambiguity

#### Scenario: Forward fixture references
- **GIVEN** rows referencing other given rows declared later, with no unsatisfiable required-reference cycle
- **WHEN** setup runs
- **THEN** references resolve independently of YAML row ordering and all writes remain inside setup

### Requirement: Explicit scenario identities
Each step SHALL use exactly `as: { user: <devIdentity name> }` or `as: { role: <ordinary declared role> }`. Every fresh database MUST provision all devIdentity users and deterministic synthetic users for roles used by its steps before execution. A synthetic caller MUST have exactly its named role and MUST NOT be System or unrestricted. Provisioned users MUST participate in normal approver and notification-recipient resolution.

#### Scenario: Stable dev user and synthetic role
- **GIVEN** manager.dev has Manager and Sales, and a case uses both manager.dev and role Manager
- **WHEN** those steps run
- **THEN** manager.dev retains both configured roles while the distinct synthetic caller has only Manager, and both have persisted user identities

#### Scenario: System cannot be impersonated
- **GIVEN** a case using `as: { role: System }`
- **WHEN** it is validated
- **THEN** it fails with KARU328 rather than acquiring platform completion privileges

### Requirement: Engine-backed scenario steps
The runner SHALL execute command with `on` and optional `input`, create with `entity` and `set`, update with `entity`, record selector and `set`, delete with `entity` and record selector, and approve/reject with `record`, `step` and optional `comment`. Each step MUST enforce normal engine authorization and transactions, including row filters, validation, rules, handlers, events, approval hooks, notifications and audit. Setup privileges MUST NOT leak into steps.

#### Scenario: Normal command effects
- **GIVEN** a live Active product and a Manager caller
- **WHEN** RepriceProduct runs with percent input
- **THEN** the handler updates price, its subscriber writes PriceChange and audit/notifications follow the normal transaction rules

#### Scenario: Create reaches approval states
- **GIVEN** seeded Brand and Category and provisioned Manager and Finance users
- **WHEN** a valid product is created through a when step and then ManagerReview and FinanceReview are approved as assigned dev users
- **THEN** normal approval requests and decisions are stored and the completion command publishes the product only after the final step

#### Scenario: No test authorization bypass
- **GIVEN** a Draft product and a Manager caller
- **WHEN** a step runs System-only PublishProduct directly
- **THEN** it is forbidden even if the model otherwise disables ordinary access checks

#### Scenario: Soft delete
- **GIVEN** a deletable aggregate and an authorized caller
- **WHEN** delete runs
- **THEN** the normal engine soft-deletes the root and live children, audits the change, and live-only expectations cannot match those rows

### Requirement: Final-step refusal expectations
An unexpectedly failing step SHALL fail the scenario immediately. Only the last step MAY fail as expected with `rejected: true` plus a nonempty `errors` list of rule or field selectors, or `forbidden: true`. These outcomes MUST be exclusive and MUST require an actual corresponding refusal. Earlier successful steps remain committed. Exceptions, missing selectors and infrastructure failures MUST never satisfy expected rejection or forbidden outcomes.

#### Scenario: Expected rule or field refusal
- **GIVEN** a last action that fails the named business rule or reports the listed field error
- **WHEN** expect requests rejected with those errors
- **THEN** the outcome matches only if every listed selector matches an actual error; additional actual errors do not fail the partial assertion

#### Scenario: Built-in business refusal selector
- **GIVEN** the final step is refused with notAvailable or referenced
- **WHEN** expect uses the same reserved identifier under errors.rule
- **THEN** it matches that actual engine error code; an unknown rule name or readonlyWhen used as a contract name fails validation

#### Scenario: Earlier refusal cannot be swallowed
- **GIVEN** three steps and an expected final rejection
- **WHEN** step two fails
- **THEN** step three is not run and the scenario fails at step two

#### Scenario: Expected failure unexpectedly succeeds
- **GIVEN** expect forbidden or rejected
- **WHEN** all steps succeed
- **THEN** the scenario fails with expected refusal against actual success

#### Scenario: Refusal with postconditions
- **GIVEN** a last rejected step and expected entity or platform rows alongside rejected/errors
- **WHEN** the outcome matches
- **THEN** the runner also checks those rows, including unchanged state from the rolled-back last step

### Requirement: Partial live entity expectations
Each row listed under an entity in expect SHALL match exactly one live record using only its listed fields, with typed scalar comparison and unique-value reference comparison. Omitted fields and unrelated live records MUST NOT affect the match. Nested value parts and child rows MUST retain their owner context. Zero or multiple matches MUST fail with expected fields and actual candidates. An empty row list MUST NOT mean that the table is empty.

#### Scenario: Partial match
- **GIVEN** several products with generated ids and stored computed fields
- **WHEN** expect lists only sku and status for one product
- **THEN** that row passes if exactly one live product matches, regardless of other rows and omitted fields

#### Scenario: Ambiguous expectation
- **GIVEN** two live products with status Draft
- **WHEN** expect lists only status Draft
- **THEN** it fails rather than selecting the first row

#### Scenario: Nested expectations
- **GIVEN** two customers with similarly labelled addresses
- **WHEN** an expectation identifies one customer and lists nested billing parts and addresses
- **THEN** parts and children are compared only under that matched root, with partial matching on each child

### Requirement: Approval and notification expectations
`expect.Approval` SHALL list rows with record, step and state, matching the stored approval step state for one resolved request rather than requiring a unique approver assignment. `expect.Notification` SHALL list recipient `to` and rendered `message`, matching stored notification rows without waiting for external delivery. Listed rows MUST each match exactly one result; unrelated platform rows MUST be ignored.

#### Scenario: Manager any has several assignees
- **GIVEN** ManagerReview has several Manager assignments and one has approved
- **WHEN** expect lists its Approved state and FinanceReview Requested
- **THEN** it matches the two step states without failing because multiple assignment rows exist

#### Scenario: Notification text and recipient
- **GIVEN** creating a product stored ProductAwaitsApproval notifications
- **WHEN** expect lists manager.dev and the exact rendered product message
- **THEN** the stored notification matches, regardless of Pending log-channel delivery

#### Scenario: Synthetic notification recipient
- **GIVEN** a scenario uses as.role Manager and that synthetic user receives a notification
- **WHEN** expect.Notification uses to.role Manager and its rendered message
- **THEN** it matches only the synthetic Manager recipient, not every user holding Manager; a role not used as a step actor fails validation

### Requirement: Business-facing approval state projection
Approval expectation states SHALL be Waiting, Requested, Approved, Rejected, Cancelled or Skipped. Requested MUST mean an active step. Rejected MUST mean a rejected decision at that step in a rejected request, even if storage marks the step Cancelled. Other states MUST reflect their stored step status. This projection MUST NOT change platform storage or engine behaviour.

#### Scenario: Rejected assignment in a cancelled step
- **GIVEN** FinanceReview has a Rejected assignment, a Cancelled stored step and a Rejected request
- **WHEN** expect lists FinanceReview state Rejected
- **THEN** the projection matches, while later cancelled steps still project Cancelled

### Requirement: Isolated deterministic execution
Every scenario SHALL use a fresh private SQLite database holding the mapped entities' tables built from their mapping,
then committed SQLite migrations applied, and platform registries synchronised. Engine timestamps and `$now` MUST share
a fixed clock, using optional ISO-8601 now or default 2026-01-01T00:00:00Z. Temporary storage MUST be cleaned up on
success and failure; deployment databases MUST remain untouched.

#### Scenario: Repeatability and cleanup
- **GIVEN** two cases using the same unique values and no explicit now
- **WHEN** the suite runs twice
- **THEN** neither case sees another's data, engine timestamps use the default instant, each run agrees, and temporary databases/connections are cleaned up after success or failure

#### Scenario: SQLite only without touching deployment data
- **GIVEN** a model with SQLite migrations and configured deployment database paths or PostgreSQL connection variables
- **WHEN** its scenarios run
- **THEN** only private SQLite storage is used and deployment databases remain untouched; missing SQLite migrations or migration errors fail rather than generating schema

#### Scenario: Mapped tables in the scenario database
- **GIVEN** `samples/legacy-orders`, whose entities are all mapped and which has no `migrations/` folder
- **WHEN** `karu test samples/legacy-orders` runs
- **THEN** each case runs on a private database holding the mapped tables, the mapped schema check passes, and every case passes

#### Scenario: Storage file for SQL Server
- **GIVEN** a copy of `samples/legacy-orders` whose storage file has `dialect: sqlserver` and `type: datetime2`, and a `sqlserver` data source
- **WHEN** `karu test` runs on the copy
- **THEN** each case runs on a private SQLite database, no SQL Server connection is opened, and every case passes

### Requirement: Development execution composition
The runner SHALL load existing extension build output without building it and use Development connector bindings and configuration. It MUST NOT perform OIDC sign-in, start scheduled jobs or escalation ticks, or run an external notification delivery worker. Missing extension output or required configuration MUST fail without exposing secret values.

#### Scenario: Prebuilt extensions and Development connectors
- **GIVEN** a model with a Development fake connector and missing extension build output
- **WHEN** scenarios are requested
- **THEN** the existing extension diagnostic is reported and no build is invoked; after an explicit developer build, normal connector calls use the configured Development binding

### Requirement: CLI selection and failure reporting
`karu test <folder> [feature]` SHALL validate the whole model, then run all cases or the named feature's cases in manifest/file declaration order. It MUST print one PASS or FAIL line per executed case and positioned expected/actual details for every failure, continue to other independent cases, and return 1 on any validation, setup, step or assertion failure, 0 on success, and 2 on usage or unknown-feature errors. No selected cases MUST report zero cases and succeed.

#### Scenario: Feature selection
- **GIVEN** catalogue and customers both declare cases
- **WHEN** `karu test samples/backoffice customers` runs
- **THEN** only Customers cases execute, with the whole model available for dependencies, and a valid feature with no cases reports zero

#### Scenario: Broken expectation
- **GIVEN** an expectation whose status is deliberately wrong
- **WHEN** the command runs
- **THEN** it exits 1, prints FAIL with the case name, the model-relative scenario file:line and expected versus actual status, then still runs later cases

#### Scenario: Invalid document is not a scenario pass
- **GIVEN** a scenario with a misspelled command
- **WHEN** the command runs
- **THEN** it reports the validation diagnostic and exits 1 without executing any case

### Requirement: Executable sample and corrected pilot examples
The backoffice catalogue and customers scenarios SHALL cover a rule refusal, state transition, forbidden command, two-step ProductApproval decisions and a stored notification. The pilot orders scenario document MUST use the same settled grammar with complete referenced data and nested lines, no seeded approvals, no per-step results, and no live/deleted assertion extension. The full pilot MUST remain documented as a design target.

#### Scenario: Backoffice suite
- **GIVEN** built backoffice extensions and committed migrations
- **WHEN** `karu test samples/backoffice` runs
- **THEN** all catalogue and customer examples pass, including ManagerReview followed by FinanceReview, rejection with comment, and the notification assertion

#### Scenario: Corrected order examples
- **GIVEN** the updated pilot orders scenarios
- **WHEN** their format and names are checked against the pilot declarations without claiming the whole pilot is supported
- **THEN** rejection first enters the approval-trigger state through when, Approval expectations identify record and step, and each case uses only supported assertion syntax

### Requirement: Integration regression provider coverage
Implementation acceptance SHALL execute PostgreSQL regression coverage with its test connection configured. It MUST reject new skips and provider-disabled skips. Only the two explicitly pinned backend baseline exceptions in design D11 MAY remain; their exact names and counts MUST be reported rather than claiming zero skips.

#### Scenario: Preserve only the approved pinned baseline exceptions
- **GIVEN** the deliberately skipped `Karu.Tests.ApprovalCancellationTests.Reentry_after_out_of_band_exit_replaces_the_stale_pending_run_instead_of_failing`, run once by the SQLite and once by the PostgreSQL provider test project, from commit `bad8a8c`
- **WHEN** the full integration regression gate runs with `KARU_TEST_POSTGRES` configured and the server reachable
- **THEN** both exact exceptions may remain skipped, all other backend cases execute, and a new or provider-disabled skip fails acceptance without silently expanding this change to fix the separate stale-approval finding

### Requirement: Count expectation
A scenario's `expect` MAY contain `count`, a map from entity names to whole numbers of zero or more. The scenario SHALL fail when the number of live records of a named entity after the `when` steps differs, reporting the expected and actual numbers. Entity names SHALL resolve as in other expectations, and an unknown name MUST be a scenario rule error.

#### Scenario: One order after a replay
- **GIVEN** a scenario whose `when` runs `Checkout` twice with the same `requestKey`
- **WHEN** it expects `count: { Order: 1 }`
- **THEN** the scenario passes

#### Scenario: Wrong count
- **GIVEN** a scenario that creates two customers
- **WHEN** it expects `count: { Customer: 1 }`
- **THEN** the scenario fails, saying 1 live Customer was expected and 2 were found
