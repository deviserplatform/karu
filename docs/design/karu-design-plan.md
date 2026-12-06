# Karu — Design Plan

Oct 27, 2026 · updated Nov 16, 2026 · @Karthick

## Summary

Karu (Tamil கரு, "core") is a .NET runtime that interprets version-controlled YAML models and serves a generic Angular web app, with no generated runtime/application source code. Optional compiler-only extension views are generated from explicitly supplied application YAML; they are never committed. Business analysts and product people configure applications in YAML. Developers write C# extension libraries for logic, algorithms, data providers and infrastructure. Humans and AI agents both work through Git, so every change is traceable.

| Area | Decision for MVP |
| --- | --- |
| Execution | Runtime interpretation of the model; no generated runtime/application code (optional compiler-only extension views) |
| Target | Responsive web app |
| Stack | .NET runtime backend; Angular 22+ with Tailwind CSS (custom theme) |
| Model format | YAML, pure configuration; no loops or logic; no new DSL; simple parser |
| Roles | Developers: extension libraries. BAs and product people: design and configure apps. Humans and AI agents mixed; every change traceable |
| Purpose | Internal tool first; open source later |
| Application model scope | Entities, aggregates, value objects, commands, queries, business rules, state machines, workflows, domain events, permissions: all in MVP |
| Queries | Declared in YAML and translated to SQL; custom SQL allowed; dynamic filters in the UI |
| Databases | SQLite for MVP; PostgreSQL and SQL Server later |
| Extension languages | C# for MVP; more languages later, Playwright-style |
| Infrastructure model | Persistence, external APIs, identity provider, scheduled jobs |
| Schema changes | Pure SQL migration scripts, verified or altered by developers or AI agents |
| Deletes | Always soft: a platform `deletedAt` field on every entity (D22) |
| Deployment | Local for MVP; containers later |
| UI model | Purely semantic; layout and breakpoints live in themes and templates owned by UI/UX designers or AI agents; one UI model for all platforms |
| Custom UI components | Not in MVP |
| Default UI | Generated from the UI model, which is based on the application model |
| UI actions | Buttons follow record state and role; named views (filter presets) feed navigation; the UI file carries hints only (D24) |
| Approvals | Multi-step approvals as platform records, modelled on ServiceNow approval records; each decision completes in one transaction (D25) |
| Notifications | A generic mechanism with pluggable channels (email, Teams, Slack, Discord later); the MVP delivers in-app notifications only (D27) |
| File layout | One file per feature |
| Data access | SqlKata compiles queries to SQL; Dapper executes all SQL and maps platform models from persistence |
| Logical types and record identity | Approved target: language-neutral scalar catalog, user-defined entity ID types with UUID default, exact provider mappings and explicit temporal/zone semantics (D28); implementation and migration pending |
| Libraries | Open source only; no commercial licences or paid tiers |

All decisions, including questions 19 to 24 from the first round, are tracked under Decisions; 27 of 28 are decided and D19 is deferred: the MVP sets no scale targets (13 November 2026). D21 to D27 were added on 29 October 2026; D28 records the approved logical-type and entity-identity target architecture on 16 November 2026, not completed implementation.

## Design principles

Seven rules turn your requirements into checks every later design choice must pass.

1. **Configuration in YAML, logic in code.** YAML holds structure, wiring and boilerplate. Anything with a loop, a branch or an algorithm is a named C# extension that YAML references. (Req 5, 6, 7; answer 5)
2. **The application model sits at the centre.** It references nothing in the UI or infrastructure models. The UI model references the application model. The infrastructure model binds the application model's named ports. The validator enforces this. (Req 1, 3)
3. **Contracts in YAML, implementations in C#.** Every extension point is declared in the model with its inputs and outputs. The model stays complete and readable, and implementations stay swappable and, later, language-neutral. (Req 7; answer 10)
4. **Convention first, override second.** A default UI is derived from the application model; explicit configuration appears only where it differs. This keeps files compact. (Req 6; answer 17)
5. **Git is the system of record.** Every change to models, themes, migrations or extensions lands as a commit with a named human or agent author. (Req 4; answer 4)
6. **Semantic UI, designer-owned presentation.** The UI model says what is on a page; themes and templates say how it looks and behaves at each breakpoint. (Answer 14)
7. **Fail at load, not at runtime.** The whole model is validated before the app starts: schema, references, layer rules and extension contracts. Errors point to file and line, which matters when BAs and agents edit YAML.

## Architecture overview

The application model is the core of the onion: the runtime interprets it, the UI layer renders it and the infrastructure layer serves it.

```mermaid
flowchart LR
    UI["<b>UI layer</b><br/>UI model (YAML)<br/>Pages and navigation<br/>Grids and forms<br/>Angular renderer<br/>Themes and templates"]
    INFRA["<b>Infrastructure layer</b><br/>Infrastructure model<br/>SQLite persistence<br/>Identity provider<br/>External API connectors<br/>Scheduled jobs<br/>SQL migrations<br/>C# adapters"]
    subgraph RT[".NET platform runtime: loader and validator, execution engines, metadata and data API, extension host"]
        CORE["<b>Application core</b><br/>Application model (YAML)<br/>Entities, aggregates, value objects<br/>Commands, queries, business rules<br/>Workflows and approvals, domain events, permissions<br/>Extension contracts + C# business logic"]
    end
    UI -- references --> CORE
    INFRA -- binds named ports --> CORE
    classDef core fill:#e8f1fb,stroke:#2b6cb0,stroke-width:2px
    class CORE core
```

*Every layer points inward to the application model.*

The application model references nothing outside the core. The UI model references it, the infrastructure model binds its named ports, and the runtime interprets all three.

How a request runs:

1. At startup the loader reads all YAML, the validator checks it, and the runtime builds the metamodel.
2. The Angular renderer fetches metadata for the user's roles and draws navigation and pages.
3. A grid calls a named query; the query engine turns it and the user's filters into SQL.
4. A button calls a command; the command engine checks permissions, runs rules and C# extensions, applies the state transition and saves.
5. Domain events reach their C# handlers; scheduled jobs run on their own schedule.

## Model structure

An application is a Git folder of small YAML files grouped by feature, plus folders for infrastructure, themes, migrations and extensions. Decision D1 settles how "one file per feature" (answer 18) and "separate layer models" (Req 3) combine: option A, one file per layer per feature.

| Option | Layout | Trade-off |
| --- | --- | --- |
| A. One file per layer, per feature | `features/orders/orders.app.yaml`, `orders.ui.yaml` | Clean layer separation; BAs and designers rarely edit the same file; more files |
| B. One file per feature with layer sections | `features/orders.yaml` with `app:` and `ui:` sections | Fewest files; layers separated only by section; more merge conflicts |

Proposed repository layout (feature folder shown for option A):

```text
my-app/
  app.yaml                    # manifest: name, features, navigation root
  features/
    orders/
      orders.app.yaml         # application model
      orders.ui.yaml          # UI model (overrides only)
  infra/                      # cross-cutting, split by concern
    datasources.yaml
    identity.yaml
    connectors.yaml
    jobs.yaml
  themes/
    default/                  # Tailwind theme + page templates
  migrations/
    sqlite/0001_init.sql
  extensions/
    Orders.Extensions/        # C# class library
```

Layer rules the validator enforces:

- **Application model** references other application elements and extension contracts only.
- **UI model** references application elements (entities, queries, commands) and template names from the theme.
- **Infrastructure model** binds the application model's named ports (data sources, identity, connectors) to concrete adapters.
- **Extensions** implement contracts declared in the application or infrastructure model.

The sketch below shows the intended density only. The complete draft for the pilot app is in [pilot-model/](pilot-model/README.md): a target that the validator does not accept yet. The JSON Schemas stay the real contract and grow one slice at a time. Decision D2 settles how conditions are expressed.

```yaml
# features/orders/orders.app.yaml (illustrative)
entities:
  Order:
    aggregate: true
    fields:
      number:   { type: string, required: true, unique: true, max: 20 }
      customer: { ref: Customer, required: true }
      status:   { type: enum, values: [Draft, Submitted, Approved, Rejected], default: Draft }
      total:    { type: decimal, computed: OrderTotal }   # C# calculation
    children:
      lines: OrderLine
  OrderLine:
    fields:
      product:  { ref: Product, required: true }
      quantity: { type: int, required: true, min: 1 }

queries:
  AllOrders:
    from: Order
    orderBy: [number]

commands:
  SubmitOrder:
    on: Order
    rules: [HasAtLeastOneLine]                          # C# rule
    transition: { from: Draft, to: Submitted }
    emits: OrderSubmitted
  ApproveOrder: { on: Order, transition: { from: Submitted, to: Approved } }
  RejectOrder:
    on: Order
    transition: { from: Submitted, to: Rejected }
    input: { reason: { type: string, required: true } }

approvals:                                              # multi-step, like ServiceNow approval records (D25)
  OrderApproval:
    on: Order
    trigger: { enters: Submitted }
    steps:
      - { name: Manager, approvers: { role: Manager }, rule: any }
    onApproved: ApproveOrder                            # run by the platform, not by a user
    onRejected: { command: RejectOrder, input: { reason: $comment } }

stateMachines:                                          # allowed moves; each command declares its own transition
  Order.status:
    Draft: [Submitted]
    Submitted: [Approved, Rejected]

permissions:
  Order: { read: [Sales, Manager], create: [Sales] }    # create, update, delete are implicit (D23)
  SubmitOrder: [Sales]
  ApproveOrder: [System]
  RejectOrder: [System]

contracts:
  OrderTotal:        { kind: calculation, input: Order, output: decimal }
  HasAtLeastOneLine: { kind: rule, input: Order }
```

```yaml
# features/orders/orders.ui.yaml (illustrative)
navigation:
  - label: Orders
    items: [ { page: OrderList, view: Drafts }, { page: OrderList, view: AwaitingApproval } ]
pages:
  OrderList:
    template: list
    grid:
      query: AllOrders
      columns: [number, customer, status, total]
      userFilters: [number, customer, status]
    views:                                              # named filter presets (D24)
      Drafts:           { where: { status: Draft } }
      AwaitingApproval: { where: { status: Submitted } }
actions:                                                # hints only; buttons follow state and role
  SubmitOrder: { intent: primary }
  OrderDetail:
    template: detail
    form:
      entity: Order
      sections:
        - { title: Header, fields: [number, customer, status] }
        - { title: Lines, grid: lines }
```

## Runtime backend (.NET)

One ASP.NET Core host loads the model, validates it as a whole and serves the application through generic endpoints driven by an in-memory metamodel. Library names below are candidates for the Phase 0 spikes, not decisions.

| Component | Responsibility |
| --- | --- |
| Model loader | Parses YAML files into nodes that keep file and line positions (candidate: YamlDotNet) |
| Validator | Checks each file against its JSON Schema, resolves references, enforces layer rules, matches contracts to loaded extensions; reports errors as file:line |
| Metamodel | Immutable, typed object graph (entity, query, command, page definitions); the single source for every engine and the metadata API |
| Command engine | Validates input, checks permissions, runs rules, applies the state transition, saves in one transaction, publishes domain events |
| Query engine | Turns query definitions plus user filters, sorting and paging into parameterised SQL; always excludes soft-deleted records (D22) |
| Rule engine | Runs field rules declared in YAML (required, min, max, length, pattern, unique) and C# rules by name |
| Workflow engine | Enforces state machines; each transition is bound to a command |
| Event dispatcher | Delivers domain events to subscribed C# handlers |
| Permission service | Enforces role grants on entities, commands and pages on the server; tells the UI what to hide |
| Metadata API | Serves the resolved UI model (navigation, pages, grids, forms, validation rules) for the current user's roles |
| Data API | Generic JSON endpoints for entities, named queries and commands |
| Job scheduler | Runs jobs declared in the infrastructure model (Quartz.NET, D13) |
| Approval engine | Creates approval rows from `approvals`, advances the steps, runs the on-approved or on-rejected command as the system, escalates through the scheduler; each decision and its on-approved command commit in one transaction (D25) |
| Notification service | Turns domain and approval events into notifications from `notifications:` rules, stores them with the business change, and delivers them through the bound channels after commit; in-app only for the MVP (D27) |
| Dialect provider | Everything specific to one database: connection, query compiler, value converter, type mapper, DDL generator, write builder (D21) |

Validation runs in two places. Field rules declared in YAML go to Angular for instant feedback and run again on the server. C# rules run on the server only, and their errors map back to fields.

## Data, queries and migrations

Queries are declared in YAML and compiled to parameterised SQL for each database dialect. Schema changes become pure SQL scripts that a developer or AI agent reviews before they run.

**Queries.** A YAML query names its source entity, fields (including fields reached through references), structured conditions, sort order and parameters. Developers can instead point a query to a `.sql` file with declared parameters and result columns. Grids declare which columns users may filter. The runtime accepts only those fields and a fixed operator set, and always binds values as parameters.

**Data access (decided, D3).** SqlKata compiles YAML queries into parameterised SQL for each dialect. Dapper executes all SQL, including developer-written `.sql` files, and maps the platform's own typed models, such as audit entries and the migration journal. Rows of YAML-defined entities come back untyped, and the runtime converts each value by its field type in the metamodel. Both sit behind a platform query-compiler interface, so SqlKata can be replaced if its maintenance stalls.

**Dialect provider (decided, D21; [ADR-0021](../adr/0021-database-dialect-provider.md)).** The query, command and migration engines work only on database-neutral input. One provider per database turns that into what the database needs, including how decimals, dates and booleans are stored. Only SQLite is built for the MVP; a golden-SQL test compiles every query for SQLite, PostgreSQL and SQL Server to catch SQLite habits leaking into the neutral layer. Follow-up 30 October 2026: the PostgreSQL provider is built (change add-postgresql-dialect); the sample back office runs on either database, selected with `--datasource`.

**Deletes (decided, D22).** Every delete is soft. The platform adds a `deletedAt` field to every entity, and the engine adds `deletedAt IS NULL` to every compiled query before the row filter. Deleting an aggregate root soft-deletes its children, and a record that live records still reference cannot be deleted. Unique fields are unique among live records only (a partial unique index). Developer `.sql` queries must add the condition themselves. Erasing personal data needs a separate purge operation, still to be decided.

**Platform tables.** Approvals, notifications and users have normalised `karu_` tables that fit any entity type: registries of entity types and definitions, and rows that point at a record by definition and record id. They are written in the same transaction as the business change. See [platform-tables.md](platform-tables.md).

**Migration flow (decided, D6).**

1. Someone changes an entity in YAML.
2. The CLI compares the model with the last committed model snapshot.
3. It writes a SQL script per target dialect, such as `migrations/sqlite/0007_add_order_priority.sql`.
4. A developer or AI agent reviews the script and adds any data migration by hand.
5. A runner applies scripts in order and records them in a journal table (candidate: DbUp).
6. At startup the runtime refuses to serve if the model and the applied schema disagree.

MVP keeps one script set for SQLite. PostgreSQL and SQL Server each get their own script set later, because the scripts are pure SQL. Follow-up 30 October 2026: `migrations/postgresql/` exists; `karu migrations add` writes one script per declared dialect with the same number and name.

**Existing databases (brownfield, planned 3 December 2026, revised 6 December 2026).** Everything above assumes Karu creates the schema. [karu-brownfield-plan.md](karu-brownfield-plan.md) extends Karu to databases that already exist, in five OpenSpec changes, without changing greenfield behaviour. Each entity becomes either `managed` (today's behaviour) or `mapped`: an existing table or view, named in a per-feature infrastructure file `infra/storage/<feature>.yaml`, that Karu reads and writes but never alters and checks against the live database at startup (`add-storage-mapping`, done). The `karu_` tables can live in their own PostgreSQL schema (`add-platform-schema`, done). Still to come: `karu db import`, uuid and string keys, and composite keys on tables nothing references, on PostgreSQL and SQLite alike. Tolerance for legacy values and `karu db adopt` are deferred until a real database needs them. The Hermes prompts for each change are in [../karu-brownfield.md](../karu-brownfield.md).

### Logical types and entity identity (D28)

**Approved target architecture, 16 November 2026; not implemented by this document update.** This decision establishes the logical type and mapping contract for subsequent OpenSpec work. Existing schemas, integer IDs, converters and UTC-only datetime behavior remain unchanged until explicit implementation and migrations. `rune` is not a separate Karu logical type: Go's alias and .NET's Unicode-scalar wrapper do not require another platform primitive. The names below describe target semantics, not already accepted YAML syntax.

#### Type architecture

Karu owns a language-neutral logical value contract. Language, JSON and database adapters implement that contract; CLR types and database column names do not define its semantics. Every type specifies its value space, nullability, canonical wire form, equality, ordering, supported operations, parameter binding, storage, and migration compatibility.

Catalog membership is not a claim of current implementation or native database support. A provider must implement declared capabilities exactly or reject the model/query with a specific unsupported-type/operation diagnostic. No silent narrowing, lossy fallback, text collation substituted for numeric ordering, or locale-dependent conversion.

#### Logical catalog

- Signed integers: int8 / sbyte, int16 / short, int32 / int, int64 / long, int128 / System.Int128.
- Unsigned integers: uint8 / byte, uint16 / ushort, uint32 / uint, uint64 / ulong, uint128 / System.UInt128.
- bigint / System.Numerics.BigInteger: arbitrary-precision signed integer, subject to explicit resource limits.
- Binary floating point: float16 / System.Half, float32 / float, float64 / double; declared binary format, rounding and range preserved even when the physical column is wider. Built-in business-data profile permits finite values only; non-finite values require an explicit extension contract.
- decimal(p,s): exact base-10 value, integer coefficient and declared fixed scale; p >= 1, 0 <= s <= p. The C# decimal mapping is allowed only within its representable value space; higher precision uses a registered exact-decimal representation. Default portable profile: p <= 18 using scaled Int64 on SQLite and numeric(p,s) on PostgreSQL; higher precision requires a certified exact mapping and operations. Bare decimal must resolve explicit model defaults rather than infer provider defaults. Input excess fractional digits are rejected unless a field explicitly declares a rounding mode. Query thresholds are not silently rounded to the compared field's scale.
- boolean / bool.
- char16 / char: exactly one UTF-16 code unit; canonical wire representation is a four-uppercase-hex-digit string, including surrogate code units, so isolated surrogates never need to be emitted as invalid Unicode text. It is an interop type, not the recommended human-character type.
- string / string: well-formed Unicode text; a single Unicode scalar is represented by a string with an explicit scalar-count constraint, not a separate rune type; no implicit Unicode normalization or case folding. Equality and ordering policy must be explicit and provider-tested.
- bytes / byte[]: opaque octets, canonical standard padded Base64 wire encoding.
- uuid / Guid: UUID value; lowercase hyphenated canonical string; accepts supported valid UUID versions on input, with UUIDv7 as the default new-ID generator.
- enum: a declared closed set of stable symbolic strings; not arbitrary CLR enum ordinals. Flags require an explicit separate extension rather than overloading a scalar enum.
- date / DateOnly; time / TimeOnly; localdatetime / DateTime with Kind.Unspecified; instant / UTC DateTime or zero-offset DateTimeOffset; datetime (alias offsetdatetime) / DateTimeOffset; zoneddatetime / a platform value containing instant, submitted offset and IANA zone ID; duration / TimeSpan; timezone / validated IANA zone identifier.

Existing int, bool and datetime names need an explicit compatibility/migration policy. int means int32 and bool aliases boolean. The proposed offset-preserving datetime must not silently reinterpret existing UTC-only datetime behavior; existing UTC datetime maps to instant in an explicit migration.

C# nint/nuint are interop aliases, not persisted architecture-dependent types: a declaration must explicitly resolve to int32/int64 or uint32/uint64. object, dynamic, pointers, void, arbitrary records/structs, Complex and SIMD/vector values are not scalar persistence types. Custom structs/value objects need registered logical mappings or structured types. Nullability is orthogonal to every type.

#### User-defined entity identity

- Each entity may select its ID's logical type; omitted ID type defaults to uuid. UUIDv7 is the default generator only for UUID IDs.
- Supported built-in ID domains are exact signed/unsigned integer types, bigint, uuid and constrained nonempty string. Custom scalar domains may qualify if they implement immutable canonical equality, indexed key storage, reference binding and generation/assignment contracts.
- Floats, booleans, binary data, decimals, temporal values, char16 and enums are not built-in ID choices. A custom extension may add another domain only with the full key contract.
- An ID is immutable, non-null and unique within its entity. ID generation is separate from value type: assigned, UUIDv7 or provider-supported sequence/identity. Non-default ID types require explicit generation/assignment policy. Integer positivity is a domain rule, not universal ID semantics.
- ref Customer is an entity relationship; it inherits Customer's resolved ID type and constraints. It cannot independently choose an incompatible representation. Ref nullability is independently declared; target existence/access/deletion follow relationship rules.
- Generic platform references include entity identity plus a type discriminator and lossless canonical key representation; they may not assume numeric record IDs. API routing, generated SDK types, lookups, audit, events, approvals, jobs and migration snapshots must preserve the declared key domain.
- Single scalar IDs only in this proposal; composite IDs require a separate design.

#### Temporal semantics and wire forms

All built-in calendar dates use the proleptic Gregorian calendar and years 0001–9999. Temporal values have explicit precision; portable time/timestamp/duration profile is microseconds (p=6). Reject nonzero discarded digits unless explicit rounding is configured; p=7 .NET round trips need a distinct exact provider profile. No leap seconds or 24:00 in the built-in profile.

- date: YYYY-MM-DD, for example 2026-11-16. No time, zone or DST.
- time: HH:mm:ss.ffffff, for example 14:30:00.000000. A wall-clock time only; no date, offset or DST.
- localdatetime: YYYY-MM-DDTHH:mm:ss.ffffff, for example 2026-11-16T14:30:00.000000. Explicitly not an instant; never interpreted in the server's local zone.
- instant: RFC 3339 UTC text, for example 2026-11-16T13:30:00.000000Z. UTC-normalized and does not retain original offset or zone.
- datetime / offsetdatetime: RFC 3339 date/time with required offset, for example 2026-11-16T14:30:00.000000+01:00. Preserves submitted offset; does not imply named-zone or DST-rule awareness. Zero offset canonicalizes to +00:00. Offset range follows the C# DateTimeOffset-compatible profile; offsets are minute-granular.
- zoneddatetime: RFC 9557 extended timestamp with offset and IANA zone name, for example 2026-11-16T14:30:00.000000+01:00[Europe/Paris]. The bracketed annotation is an RFC extension, not plain ISO 8601/RFC 3339 syntax.
- duration: signed ISO 8601 day/time-only duration, for example PT1H30M, with no calendar months or years. Exact elapsed time, not calendar arithmetic. Range constrained to TimeSpan and selected precision. Zero canonicalizes to PT0S; other values normalize day/hour/minute/second components with trailing fractional zeros removed.
- timezone: IANA identifier, for example Europe/Paris; not an abbreviation such as CET and not a fixed numeric offset masquerading as a region.

A numeric offset is not a named time zone. A named time zone carries historical transition rules; DateTimeOffset alone does not. zoneddatetime retains the original numeric offset and zone identity; DST state is derived using zone rules, not an independent editable Boolean. Expose the loaded TZDB version; an audit requiring exact historical rule replay must additionally retain a rule-version snapshot.

For zone-qualified input, reject unknown zones, invalid offset/zone combinations and nonexistent local times. Repeated local times require the valid explicit offset to choose an occurrence; never silently select the server default. Existing stored instants and submitted offsets are not rewritten on a TZDB update; report a discrepancy against newer rules. Future recurring schedules are a separate local-time-plus-zone policy, not inferred from a fixed timestamp.

Temporal equality/order: instant, datetime and zoneddatetime compare by instant, with representation equality offered separately where offset/zone identity matters. date/time/localdatetime compare their calendar components. Local calendar-day arithmetic and elapsed-duration arithmetic are distinct, particularly across DST transitions.

#### Transport and provider mapping

JSON: int8 through uint32 use numbers; int64, uint64, int128, uint128 and bigint use canonical decimal strings. decimal uses exact decimal strings with declared scale. Finite float values use round-trip-capable JSON number encoding. enum/string use strings; boolean uses JSON Boolean; char16, bytes, uuid and temporal forms follow their contracts above. Native client bindings may use appropriate language types without changing the wire form.

PostgreSQL: use uuid; integer-family columns or numeric(p,0) with exact range constraints where native integer widths are insufficient; real/double precision with declared float-width validation; numeric(p,s); boolean; text; bytea; date; time; timestamp without time zone for localdatetime; timestamptz for instants. Fixed-duration storage uses exact signed microseconds where representable, not calendar-month semantics. Arbitrary integers/decimals require an explicit precision/resource profile.

SQLite: signed Int64-representable integers use INTEGER plus range validation; extended integers use canonical exact storage plus exact query operations, not ordinary lexicographic numeric comparisons; float storage must preserve declared float semantics; portable exact decimals use scaled INTEGER; booleans use constrained INTEGER; UUID/text/time forms use TEXT; bytes use BLOB. Extended numeric arithmetic/comparison/aggregate support requires an exact certified extension or is refused.

Offset-preserving datetime stores the instant and submitted offset separately on PostgreSQL; zoneddatetime additionally stores the IANA zone. SQLite can use corresponding component columns. Canonical strings are the API format, not permission to sort differing-offset timestamps lexicographically. PostgreSQL timestamptz alone does not retain the original offset or IANA zone.

Custom mappings must declare exactness, read/write conversion, canonical wire form, parameter binding, key eligibility, equality/order/filter/aggregate/arithmetic capabilities, physical schema and migration compatibility. Applications reference logical types; infrastructure selects mappings. Provider support and portability are tested capabilities, not promises inferred from a CLR type.

#### Compatibility, migration and acceptance

Existing `int` resolves to `int32`, and `bool` aliases `boolean`. Introducing offset-preserving `datetime` requires an explicit model upgrade from the existing UTC-only interpretation to `instant`; never reinterpret stored values silently. ID-type changes require a reviewed data migration covering business and platform references. This approval changes neither existing IDs nor migrations.

**Implementation sequence (16 November 2026).** Defer D28 implementation until the current `add-sql-queries` change is fully implemented, its required verification gates pass and its outstanding acceptance decisions are settled. Then prepare a separate OpenSpec change for this approved contract; do not fold the identity/type-system migration into the current change.

**Follow-up 3 December 2026, revised 6 December 2026 (brownfield).** The [brownfield plan](karu-brownfield-plan.md) implements the identity part of this contract in changes `add-record-keys` and `add-composite-keys`: typed single ids (int, uuid, string) with assigned, identity, sequence or database-default generation, references that take their target's key type, and a lossless canonical key in platform records. It amends D28 in three ways, each to be recorded in an ADR before implementation: composite keys are designed, limited to entities that nothing references (ADR-0046); the default for an entity with no declared id stays int64 identity instead of uuid, and every integer id stays a JSON number instead of a decimal string (ADR-0045). UUIDv7 generation, int64 ids as strings, date key parts, the rest of the type catalogue and the temporal semantics remain unimplemented.

Implementation requires a separate OpenSpec change covering schemas, metamodels, generated extension views, API/JSON contracts, UI controls and precision-safe client values, query parameters, provider mappings, platform records and migration snapshots. Tests must cover value boundaries and invalid inputs, lossless round trips, provider parity for equality/order/filter/arithmetic/aggregates, custom ID domains and reference integrity, JSON numeric precision, and daylight-saving gaps/overlaps and zone-rule changes. Native column availability is not proof of semantic parity.

#### Standards and references

- Microsoft: Numerics in .NET — https://learn.microsoft.com/en-us/dotnet/standard/numerics
- Microsoft: Integral numeric types — https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/builtin-types/integral-numeric-types
- Microsoft: Date/time type selection — https://learn.microsoft.com/en-us/dotnet/standard/datetime/choosing-between-datetime
- Microsoft: Character encoding in .NET — https://learn.microsoft.com/en-us/dotnet/standard/base-types/character-encoding-introduction
- RFC 9562: UUIDs — https://www.rfc-editor.org/rfc/rfc9562.html
- RFC 9557: Timestamps with additional information — https://www.rfc-editor.org/rfc/rfc9557.html
- PostgreSQL: Date/time types — https://www.postgresql.org/docs/current/datatype-datetime.html

## Extension SDK

Developers write C# class libraries that implement contracts declared in YAML. The runtime discovers them, checks them against their contracts at load and calls them by name. The model stays readable and the code stays unit-testable.

| Extension kind | Contract declared in | Example |
| --- | --- | --- |
| Calculation (computed field) | Application model | `OrderTotal` |
| Rule (validation or transition guard) | Application model | `HasAtLeastOneLine` |
| Command handler (custom behaviour) | Application model | Approve with a credit-limit check |
| Domain event handler | Application model | Notify on submit |
| Data provider (non-SQL source) | Infrastructure model | Exchange rates from an API |
| External API connector | Application model (a named port), bound in the infrastructure model (D26) | Payment or ERP service |
| Identity adapter | Infrastructure model | Map provider claims to roles |
| Notification channel | Platform SDK contract, bound in the infrastructure model (D27) | Email, Teams, Slack, Discord |
| Scheduled job | Infrastructure model | Nightly reconciliation |

The SDK ships as a NuGet package with the contract interfaces and test helpers. Two decisions shape it, and the Phase 0 spike confirmed both:

Follow-up 2 November 2026 (change add-extension-sdk): calculations (computed and stored fields) and rules are built. For now the SDK is a project reference, not a NuGet package: `src/Karu.Extensions.Sdk` (the `EntityRecord` record API, `Calculation<T>`, `Rule`, `[KaruContract]`, the invoker interface), the in-process host `src/Karu.Extensions`, and the test helpers `src/Karu.Extensions.Testing` (`ExtensionTestHost`: load a model folder and an extension assembly, build records by field name, run calculations and rules through the runtime's invoker, with no database). Extension projects live in `<model>/extensions/<Project>/`; Karu loads their build output and never builds them. The sample's `Catalogue.Extensions` and its `Catalogue.Extensions.Tests` show the pattern ([src/Karu.Extensions.Sdk/README.md](../../src/Karu.Extensions.Sdk/README.md)). Handlers, events and subscribers followed (below); the typed generator is described in the later implementation follow-up.

Follow-up 3 November 2026 (change add-handlers-and-events): command handlers, domain events and event subscribers are built. A command (custom, or the explicit create, update or delete form) names a `commandHandler` contract in `handler:`, which returns changes to its record or errors (`CommandHandler`, `HandlerResult`); `emits:` lists the events it fires, and a feature's `subscribers:` bind `eventHandler` contracts (`EventSubscriber`, `EventRecord`, `SubscriberResult`) that create records or run custom commands of their own feature. Subscribers run in the command's transaction, and any failure rolls everything back ([ADR-0028](../adr/0028-same-transaction-event-subscribers.md)); the outbox is the named exit. The test helpers gain `Handle` and `Dispatch`.

Implementation follow-up (add-typed-records): extension projects can opt into the separate Roslyn generator using application `*.app.yaml` AdditionalFiles. It emits compiler-only read-only entity views, command/event inputs and contract bases; no generated source is maintained, committed, or used by runtime interpretation. The backoffice sample uses this API for calculations, rules, a command handler and an event subscriber. The dependency-free SDK and untyped extension path remain supported; event values and calculation outputs preserve nullable runtime semantics.


- **How code sees model data (D4, decided).** Entities exist only as YAML. Extensions use an untyped record API (`order.Get<decimal>("total")`) first, then typed C# generated at build time by a Roslyn source generator, never committed. The spike found the generator small and low-risk, so it can come earlier than Phase 3.
- **Where code runs (D5, decided).** In-process, behind one invoker interface. The spike ran the same extension out of process at about 30 times the cost per call, which is the exit path for future languages.
- **Future languages.** Contract inputs and outputs are kept serialisable as JSON from day one. A later Node, Python or Java host can then talk to the core over a wire protocol, Playwright-style, without changing contracts.

## UI runtime (Angular + Tailwind)

A single Angular 22+ app renders every page from the metadata API. The UI model says what is on a page; the Tailwind theme and page templates decide layout, breakpoints and look.

- **Shell.** Sign-in, navigation from the UI model, and routes built at runtime from the page list.
- **Page templates.** Proposed minimum set: list, detail and form. The final set is agreed with the UI/UX designer.
- **Grid.** Sorting, paging and user-defined filters on the columns the UI model allows. The grid component must be open source, such as Angular CDK table or AG Grid Community, never a commercial edition.
- **Form.** Data types map to input controls, references map to lookups, child collections map to nested grids.
- **Actions (D24).** No page lists its buttons. For each record the renderer shows the create, edit, delete and command buttons that its state, the user's role and `availableWhen` allow. A command with `input` opens a dialog built from that input. The UI file's `actions` block holds hints only (`intent`, `confirm`).
- **Views (D24).** A list page can declare named filter presets that use only its allowed user filters. Navigation points at a page and a view, so "Drafts" and "Awaiting approval" are views of one list, not separate queries.
- **Approvals (D25).** A "My approvals" page and an Approvals list on each record let approvers decide with a comment.
- **Notifications (D27).** A bell with an unread count and a "My notifications" page show in-app notifications; other channels are added as adapters.
- **Validation.** Field rules from YAML run in the browser; server-side rule errors map back to fields.
- **Theme.** Tailwind design tokens (colours, spacing, typography) live in `themes/` in Git, owned by designers or AI agents.

Two decisions shape how this is built, and the Phase 0 spike confirmed both:

- **Default UI (D7, decided).** Computed at runtime on the server, with the UI model holding overrides only. A CLI command prints the effective UI so every screen is still reviewable.
- **Template delivery (D8, decided).** Layout templates are Angular components compiled into the renderer; colours and typography are runtime CSS variables. A layout change means a rebuild; a theme change does not. Because Tailwind sees only compiled classes, the UI model carries no CSS class names.

## Traceability and tooling

Git is the audit trail: every change is a commit with a named human or agent author, reviewed through a pull request, and the running app reports which commit it runs.

- **Review.** Branch protection and required review on model, theme, migration and extension changes.
- **Ownership.** A CODEOWNERS file per folder (proposal): BAs own `features/`, designers own `themes/`, developers own `extensions/` and `migrations/`.
- **Agent identity.** AI agents commit under their own identity, with a trailer naming the person who asked for the change.
- **Runtime stamp.** The runtime writes the model's commit SHA into logs and API responses, so any behaviour traces back to a commit.
- **Editor support.** A JSON Schema for each file type gives autocomplete and inline errors in VS Code, for BAs and agents alike.
- **CLI.** Commands such as `validate`, `diff`, `migrate`, `scaffold` and `run`, used locally, by agents and in CI.
- **CI.** Validate the model, check migrations match the model, fail on any dependency without an open-source licence, run extension tests, then build.
- **CI status.** `.github/workflows/ci.yml` implements this (add-ci-and-governance, Phase 5.3): backend and PostgreSQL tests, sample validate, migrations check and scenarios, Playwright, licence check and agent trailer check.
- **Agent guide.** A short conventions file in each app repository so agents produce valid models on the first try.

Decided (D11): BAs work in VS Code with JSON Schemas and Git for the MVP; a web editor is revisited after the pilot.

## MVP roadmap

The MVP lands after phase 5, and each earlier phase ends in a runnable app with a gate you can check.

```mermaid
flowchart TB
    subgraph ROW1[" "]
        direction LR
        P0["<b>0 · Decide and spike</b><br/>Close Phase 0 decisions<br/>Spike data access, typing,<br/>templates and rendering<br/><i>Gate: decisions recorded as ADRs</i>"]
        P1["<b>1 · Walking skeleton</b><br/>One entity from YAML to SQLite,<br/>CRUD API and a default<br/>list and form<br/><i>Gate: a feature runs from YAML with no new code</i>"]
        P2["<b>2 · Application core</b><br/>Aggregates, value objects,<br/>queries, user filters,<br/>rules, commands, roles<br/><i>Gate: the pilot's main feature works end to end</i>"]
        P0 --> P1 --> P2
    end
    subgraph ROW2[" "]
        direction LR
        P3["<b>3 · Logic and workflows</b><br/>C# SDK: calculations, rules,<br/>command and event handlers,<br/>state machines, approvals<br/><i>Gate: logic added without changing the platform</i>"]
        P4["<b>4 · Infrastructure</b><br/>Identity provider, API connectors,<br/>jobs, custom SQL queries<br/><i>Gate: real sign-in and integrations work</i>"]
        P5["<b>5 · MVP hardening</b><br/>UI overrides, themes and templates,<br/>CLI, schemas, CI,<br/>traceability rules<br/><i>Gate: MVP exit criteria met (agreed under D20)</i>"]
        P3 --> P4 --> P5
    end
    ROW1 --> ROW2
    classDef mvp fill:#e8f1fb,stroke:#2b6cb0,stroke-width:2px
    class P5 mvp
```

*Each phase ends in a runnable app; the MVP lands after phase 5.*

Follow-up 13 November 2026: Phase 3 is done; its nine changes are archived (build status below). Escalation moves to Phase 4; delegation and external notification channels stay open.

Follow-up 16 November 2026: Phase 4 is done; its four changes are archived (build status below). Data providers move to when a feature needs one.

Follow-up 21 November 2026: Phase 5 is done and the MVP exit criteria are met (MVP gate on `feat/mvp-gate`, build status below). Gate failure: with inventory in the sample, `dotnet test Karu.slnx` failed 67 platform tests that pin the two-feature sample (for example `tests/Karu.Cli.Tests/SampleCustomers.cs`); resolved by keeping inventory out of the committed sample, so the sample stays catalogue and customers.

Answer 8 makes every concept MVP scope, so phases 1 to 4 are internal milestones. The gates are proposals for you to adjust. A pilot app (D20) should run from Phase 1 so each gate is tested against real requirements.

Phase 0 spikes (findings in `spikes/<name>/FINDINGS.md`):

- [x] Data access: SqlKata and Dapper on SQLite behind the query-compiler interface (D3). PostgreSQL was left out of the MVP on 27 October. Follow-up 30 October 2026: PostgreSQL is built (change add-postgresql-dialect), SqlKata and Dapper on Npgsql behind the same interface.
- [x] Extension typing and hosting: one calculation and one rule built each way (D4, D5)
- [x] Angular renderer: one list and one form drawn from metadata, with a Tailwind theme build (D8)
- [ ] YAML schema and validator: built and tested; the VS Code check (spikes/yaml-validator/VSCODE-CHECK.md) still needs a person (D1, D2, D11)

No ADR is superseded. The spikes proposed amendments to 15 ADRs (0001 to 0005, 0007 to 0011 and 0014 to 0018). All were applied on 29 October 2026; ADR-0011 stays open until the VS Code check is done. Follow-up 21 November 2026: the VS Code check passed at the MVP gate.

Build status (updated 21 November 2026). Each slice is one OpenSpec change; the archive is the record of what is done.

| Phase | Change | Status |
| --- | --- | --- |
| 1 · Walking skeleton | `add-walking-skeleton` | Done, merged and archived (243 backend tests, 28 browser tests on 29 October) |
| 1 · Walking skeleton | `add-postgresql-dialect` | Done and archived: PostgreSQL provider beside SQLite |
| 2 · Application core | `add-references-and-queries` (build step 1) | Done and archived: `ref` fields, lookups, named queries, soft-delete storage |
| 2 · Application core | `add-ui-overrides` (build step 2) | Done and archived: `*.ui.yaml` list and detail pages, query columns and user filters, form sections, navigation, record read and update, `karu ui` |
| 2 · Application core | `add-commands-and-state-machines` (build step 3) | Done and archived: commands and state machines, roles and permissions, dev identity, effective UI per user, record action buttons, `actions` hints, `karu ui --user`, and the sample with roles, the Product lifecycle and six dev users |
| 2 · Application core | `add-views` (build step 4) | Done and archived: `views` on list pages (`where` on the page's `userFilters`), navigation items with a `view`, the `view` parameter of `/api/list`, views in the metadata and `karu ui`, the renderer's view links and picker, and the sample's `DraftProducts`, `ActiveProducts` and `DiscontinuedProducts` |
| 3 · Logic and workflows | `add-alter-migrations` (stage 3.1) | Done and archived 2026-11-02: add, drop, rename (`renamedFrom`) and type-change migrations that keep rows; index changes |
| 3 · Logic and workflows | `add-extension-sdk` (stage 3.2, build step 5) | Done and archived 2026-11-02: `contracts` (calculation, rule), `computed` and `stored` fields, `rules`, `reads`, the SDK, in-process host and test helpers |
| 3 · Logic and workflows | `add-handlers-and-events` (stage 3.3, build step 5) | Done and archived 2026-11-03: `handler`, `emits`, `events`, `subscribers` in the command's transaction (ADR-0028) |
| 3 · Logic and workflows | `add-typed-records` (stage 3.4) | Done and archived 2026-11-04: Roslyn generator for compiler-only typed views and contract bases (ADR-0004) |
| 3 · Logic and workflows | `add-approvals-engine` (stage 3.5, build step 6) | Done and archived 2026-11-06: platform tables, `approvals`, `[System]`, `$comment`, `approverResolver`, decision API, one-transaction rule |
| 3 · Logic and workflows | `add-approvals-ui` (stage 3.6, build step 6) | Done and archived 2026-11-09: My approvals page, the record's Approvals list, decision dialog, the sample's `ProductApproval` |
| 3 · Logic and workflows | `add-children-and-value-objects` (stage 3.7, build step 7) | Done and archived 2026-11-10: `children`, child grids, collection `readonlyWhen`, soft-delete cascade, `valueObjects` |
| 3 · Logic and workflows | `add-conditions-audit-row-filter` (stage 3.8, build step 7) | Done and archived 2026-11-11: `requiredWhen`, field `readonlyWhen`, audit trail, `rowFilter` |
| 3 · Logic and workflows | `add-notifications` (stage 3.9, in-app part of build step 8) | Done and archived 2026-11-12: `notifications`, platform tables, `inApp` and `log` channels, bell and My notifications |
| 4 · Infrastructure | `add-connector-ports` (stage 4.1, build step 8) | Done and archived 2026-11-13: `ports`, `uses`, connector bindings, adapters, settings and secrets |
| 4 · Infrastructure | `add-jobs-and-escalation` (stage 4.2, build step 8) | Done and archived 2026-11-14: Quartz in-memory scheduler, jobs, `karu_job_run`, `escalate` and the `escalated` trigger |
| 4 · Infrastructure | `add-oidc-sign-in` (stage 4.3, build step 8) | Done and archived 2026-11-15: OIDC provider, cookie sessions, stored roles (`karu_user_role`), OpenIddict development server |
| 4 · Infrastructure | `add-sql-queries` (stage 4.4) | Done and archived 2026-11-16: query `params`, per-dialect `sql` files, `unfiltered`, read-only sessions and report pages |
| 5 · MVP hardening | `add-backoffice-shell` (stage 5.1) | Done and archived 2026-11-17: Tailwind 4.3, semantic component classes, activity bar, sidebar panel, status bar, light and dark mode, group icons, model themes |
| 5 · MVP hardening | `add-scenario-tests` (stage 5.2, build step 9) | Done and archived 2026-11-20: `*.scenarios.yaml` and its schema, KARU328, `karu test`, the sample's scenarios |
| 5 · MVP hardening | `add-ci-and-governance` (stage 5.3) | Done and archived 2026-11-21: `ci.yml`, `karu migrations check`, licence check, app repository kit, agent `Requested-by:` trailers |
| 5 · MVP hardening | MVP gate (stage 5.4, branch `feat/mvp-gate`) | Done 2026-11-21: inventory added as a BA and `AvailableStock` as a developer with no platform change; validate, migrations check, `karu test` and fresh SQLite and PostgreSQL migrations passed. Inventory is kept out of the committed sample because platform tests pin the two-feature sample. External notification channels come after the MVP |

The slice-by-slice backlog is the [build order in the pilot model](pilot-model/README.md#suggested-build-order-one-openspec-change-each), and the finished changes are in `openspec/changes/archive/`. Open questions to settle before later slices are listed in the same README. Alter migrations are built (change `add-alter-migrations`, 2026-11-02; pilot-model questions 9 and 14): a slice that changes existing tables generates an alter script with `karu migrations add` and keeps the rows, instead of recreating the dev database as `add-references-and-queries` did. Dropping and renaming entities still need a recreated dev database.

## Decisions

Twenty-seven of twenty-eight decisions are made. D19 is deferred: on 13 November 2026 you chose to set no scale and performance targets for the MVP. D21 to D27 were added on 29 October 2026 while drafting the pilot model and have ADRs 0021 to 0027; their "Needed by" phases are proposals. D28 was approved on 16 November 2026 and is recorded in this plan; it does not claim an implementation or create or renumber an ADR.

| # | Decision | Choice (options while open) | Needed by | Status |
| --- | --- | --- | --- | --- |
| D1 | Feature file layout | A: one file per layer per feature | Phase 0 | Decided |
| D2 | Conditions in YAML (guards, visibility, cross-field checks) | Structured conditions (field, operator, value; all, any, not), with named C# rules for anything more | Phase 0 | Decided |
| D3 | Data access | SqlKata compiles SQL; Dapper executes it and maps platform models | Phase 0 | Decided |
| D4 | How extension code sees model data | Untyped record API first; typed C# from a Roslyn source generator in Phase 3 | Phase 0 | Decided |
| D5 | Where extension code runs in MVP | In-process, behind one invoker interface with JSON-serialisable contracts | Phase 0 | Decided |
| D6 | Migration authorship | Platform generates SQL from the model diff; people or agents review; renames use a renamedFrom hint | Phase 1 | Decided |
| D7 | Default UI | Computed at runtime; UI YAML holds overrides only | Phase 1 | Decided |
| D8 | Template delivery | Layout templates as compiled Angular components; colours and typography as runtime CSS variables | Phase 0 | Decided |
| D9 | Domain concepts | Inside the application model | Phase 0 | Decided |
| D10 | Applying model changes | Hot reload in development; restart with migrations in production | Phase 1 | Decided |
| D11 | BA authoring tool for MVP | VS Code with JSON Schemas and Git; revisit after the pilot | Phase 0 | Decided |
| D12 | Identity provider for MVP | Each app chooses its OpenID Connect provider; OpenIddict for development, alongside the development-only fake identity | Phase 4 | Decided; built (add-oidc-sign-in) |
| D13 | Job scheduler | Quartz.NET | Phase 4 | Decided |
| D14 | .NET version | .NET 10 LTS | Phase 0 | Decided |
| D15 | Cross-references and safe renames (Q19) | By name, qualified as Feature.Element across features; a CLI rename command | Phase 1 | Decided |
| D16 | Model format versioning (Q20) | Schema version field from day one; upgrade tooling at the first breaking change | Phase 1 | Decided |
| D17 | Testing model logic (Q21) | YAML scenario tests, C# unit tests for extensions, Playwright smoke tests per template | Phase 2 | Decided |
| D18 | Cross-cutting scope (Q22) | MVP: audit trail, localisation-ready labels, row-level filter hook. Later: multi-tenancy, offline, export | Phase 0 | Decided |
| D19 | Scale and performance targets (Q23) | Users, record volumes, response times; none for the MVP, revisit after it | After the MVP | Deferred (13 November 2026) |
| D20 | Pilot app and MVP exit criteria (Q24) | Exit criteria agreed: a BA adds a feature without a developer; a developer adds a calculation without touching the platform; running behaviour traces to a commit. Pilot: the back office of a consumer-electronics web shop (proposed features: catalogue, inventory, orders, customers, returns); the storefront comes later | Phase 0 | Decided |
| D21 | Database dialect provider | One provider per database (connection, query compiler, value converter, type mapper, DDL generator, write builder); engines stay database-neutral | Phase 1 | Decided ([ADR-0021](../adr/0021-database-dialect-provider.md)) |
| D22 | Deletes | Always soft: a platform `deletedAt` field; unique fields unique among live records; a purge for personal data to be decided | Phase 2 | Decided ([ADR-0022](../adr/0022-soft-delete.md)) |
| D23 | Standard commands and conditions | Create, update and delete are implicit, with an optional explicit command form; events only when declared in `emits`; state fields change only by command; `availableWhen` and `readonlyWhen` are enforced on the server | Phase 2 | Decided ([ADR-0023](../adr/0023-standard-commands-and-conditions.md)) |
| D24 | UI actions and views | Buttons follow record state, role and `availableWhen`; the UI file carries hints only; named views (filter presets) feed navigation | Phase 2 | Decided ([ADR-0024](../adr/0024-ui-actions-and-views.md)) |
| D25 | Approvals | Multi-step approvals as platform records, like ServiceNow approval records: ordered steps, approvers by role (a C# resolver for more), system-run on-approved and on-rejected commands completed in one transaction with the last decision; generic normalised tables | Phase 3 | Decided; escalation built, delegation out of MVP (pilot-model questions 18 and 19; [ADR-0025](../adr/0025-multi-step-approvals.md)) |
| D26 | Connector ports | Connector contracts (ports) are declared in the application model and bound to adapters in the infrastructure model | Phase 3 | Decided ([ADR-0026](../adr/0026-connector-ports-in-application-model.md)) |
| D27 | Notifications | A generic mechanism: rules in the application model, pluggable channel adapters bound in the infrastructure model; the MVP delivers in-app notifications only | Phase 3 | Decided ([ADR-0027](../adr/0027-notifications.md)) |
| D28 | Logical types and entity identity | Language-neutral scalar catalog; user-defined ID types, default UUID/UUIDv7; reference types inherit target IDs; exact custom provider mappings; explicit date/time, offset, zone and DST semantics | Before logical-type implementation | Decided; implementation pending ([contract](#logical-types-and-entity-identity-d28)) |
| D29 | Named field types and short fields | A feature declares `types:` (a built-in type with constraints, one level); a field is `Name` or `Name?` (built-in, type, entity or value object), required unless `?`; both expand to the long form before validation | Post-MVP | Decided; built ([ADR-0030](../adr/0030-named-field-types-and-shorthand.md); change add-field-types) |
| D30 | Record ownership | `ownership: { field, staff }` or `{ via }` on an entity: reads show the caller's own records (staff and System see all), create stamps the owner, references to owned records must be visible; ANDed with any row filter | Post-MVP | Decided; built ([ADR-0031](../adr/0031-record-ownership.md); change add-record-ownership) |
| D32 | Idempotent commands | `idempotent: <input>` names a required string input as the request key; a successful run is stored in `karu_command_request`; a replay (same key, caller and other input) answers with the current record and runs nothing, before availability; a reused key is 409 | Post-MVP | Decided; built ([ADR-0032](../adr/0032-idempotent-commands.md); change add-idempotent-commands) |
| D33 | Collection commands | A child collection declares `key: <field>` (no two live items share it on any save path, `duplicateKey`); a custom command declares `collection: { name, action: add \| change \| remove }` with optional `merge: { field: sum }` and `fields`; its input is derived from the child; the action runs after availability, follows the collection `readonlyWhen`, and a handler sees the result | Post-MVP | Decided; built ([ADR-0033](../adr/0033-collection-commands.md); change add-collection-commands) |
| D34 | Reference snapshots and conditions | `snapshot: <path>` on a field copies the value at the end of a reference path when the record or item is created or the reference changes, takes the source's type and is read-only after that (trusted code may supply it); `refWhen: <condition>` on a reference field is an ADR-0002 condition on the target, checked on every write that sets or changes the reference | Post-MVP | Decided; implementation pending ([ADR-0034](../adr/0034-reference-snapshots-and-conditions.md); change add-reference-snapshot) |
| D35 | Command cascades | Rejected: chaining commands (`then:`, `forEach:`) stays in C# handlers, because it needs loops, branches and value bindings; design principle 1 is unchanged; typed handler data makes handlers cheaper instead | Post-MVP | Rejected ([ADR-0035](../adr/0035-command-cascades.md)) |
| D31 | Model style and formatter | The format stays YAML; block style for structure, flow style for small leaf maps, short fields; `karu fmt` (and `--check`) rewrites files without changing meaning; `app.yaml` may declare `types:` for every feature | Post-MVP | Decided; built ([ADR-0036](../adr/0036-model-style-and-formatter.md); change add-model-format) |
| D36 | Row filters in YAML | `rowFilter:` may be `{ where, staff }`, an ADR-0002 condition without parameters, with staff and System seeing every record; contract names keep working for filters that need code; YAML rules and field-to-field comparisons deferred | Post-MVP | Decided; implementation pending ([ADR-0037](../adr/0037-row-filters-in-yaml.md); change add-yaml-row-filters) |
| D37 | Typed handler data | The generator emits one `IHandlerData` extension method per target named in a `data:` list (typed query parameters and rows, `<Command>Args` and `<Entity>Values` with `required` members); the lists stay the run-time permission boundary and the string calls keep working | Post-MVP | Proposed ([ADR-0038](../adr/0038-typed-handler-data.md); change add-typed-handler-data) |

## Recommendations

My preferences follow three tests: keep logic out of YAML, keep the MVP small, and keep every exit open. You accepted all of them on 27 October 2026; D19 is deferred past the MVP. D21 to D27 came from the pilot-model review on 29 October 2026.

- **D1 · A, one file per layer per feature.** Req 3 asks for separate models, and per-layer files let the validator, CODEOWNERS and diffs work per layer. With D7, most features need no UI file at all. Not B: one file mixes layers, so every review and merge crosses them.
- **D2 · Structured conditions, with named C# rules for anything more.** The query `where` grammar (field, operator, value; all, any, not) is needed anyway, so reusing it for guards and visibility adds no new syntax. It translates to SQL and also runs in the browser. Not rules only: BAs would need a developer for "visible when status is Draft", which breaks answer 4. Not CEL or JSONLogic: expression strings are a DSL in disguise, and JSONLogic's arithmetic and array operations invite logic into YAML.
- **D3 · Decided: SqlKata and Dapper, behind your own query-compiler interface.** SqlKata compiles YAML queries into dialect SQL for SQLite, PostgreSQL and SQL Server, taking table and column names directly. Dapper executes all SQL, including developer-written `.sql` files, and maps the platform's own typed models from persistence. Both are open source (MIT and Apache 2.0). Risk: SqlKata's latest release is v4.0.1 from February 2025 ([source](https://dev.co/databases/open-source/querybuilder)), so the interface keeps an exit to an own translator.
- **D4 · Typed C# generated at build time by a Roslyn source generator, on top of an untyped record API.** A renamed YAML field then breaks the extension build, not production. Generated types live only in the compiler, never in Git, so Req 5 holds. The untyped API is the runtime's own representation and ships first; the generator follows in Phase 3. Not hand-written types: they duplicate the model and drift, the source-code upkeep Req 5 rejects.
- **D5 · In-process for MVP.** Trusted, C#-only, internal code runs fastest and debugs simplest in one process. Calls go through one invoker interface with JSON-serialisable contracts, so an out-of-process host slots in later. Not out-of-process now: serialisation, process lifecycle and cross-process debugging cost real effort before anyone needs isolation. Revisit when open-sourcing or adding a second language.
- **D6 · The platform generates SQL from the model diff; people or agents review.** DDL for each entity change is boilerplate, which answer 5 assigns to configuration. Data migrations are added by hand in the same script. Renames are ambiguous in a diff, so YAML gets a `renamedFrom:` hint and the generator flags guesses. Not hand-written only: slower, error-prone, and drift is caught only at startup.
- **D7 · Computed at runtime, with UI YAML for overrides only.** Computed defaults follow the model automatically, so a new field appears without anyone editing UI files. A CLI command prints the effective UI of a feature, so reviewers still see every screen. Not scaffolding: generated files go stale on the first model change, and people then maintain them, which Req 5 rules out.
- **D8 · Layout templates as compiled Angular components; colours and typography as runtime CSS variables.** Angular compiles templates ahead of time, and Tailwind emits CSS only for classes it sees at build time; compiled templates fit both. Tailwind v4 exposes theme tokens as CSS variables ([source](https://stevekinney.com/courses/tailwind/colors-and-css-variables)), so branding can still change without a rebuild. Not runtime templates: they need a template format, which is a new DSL, plus runtime compilation and class safelists. Cost: a layout change means a rebuild, acceptable because layouts change far less often than models.
- **D9 · Inside the application model.** Req 3 names three models, answer 8 puts domain concepts in the application model, and BAs think in features. The metamodel still keeps domain and use-case definitions apart, and the validator stops entities from referencing commands or pages. Splitting later is a file-layout change, not an architecture change. Not a separate model: a fourth file per feature for little gain at MVP size.
- **D10 · Hot reload in development; restart with migrations in production.** Seeing a YAML change in seconds is the main payoff of runtime interpretation for BAs and agents. In production, model, schema and extensions must change together under one commit; a restart guarantees that and keeps the commit stamp true. Not hot reload everywhere: in-flight requests on an old model and half-applied schema changes.
- **D11 · VS Code with JSON Schemas and Git.** Nothing extra to build: schemas give autocomplete and inline errors, and agents use the same files. A web editor is a product of its own (concurrency, Git integration, permissions), a large addition to an already large MVP. Cost: BAs need basic Git; a preconfigured workspace and the Git host's web editor ease that. Revisit after the pilot.
- **D12 · An external OpenID Connect provider, the one your organisation already runs, plus a development-only fake identity.** ASP.NET Core's standard OpenID Connect handler covers most providers. The fake (fixed users and roles from YAML) keeps local runs simple and is refused outside development. Not local accounts: password storage, resets and MFA are security work you would throw away later.
- **D13 · Quartz.NET.** Its Apache 2.0 licence suits the open-source plan, persistent job stores cover SQLite, PostgreSQL and SQL Server, and clustering is ready for containers. YAML schedules map to Quartz triggers; note its cron format adds a seconds field. Not Hangfire: built mainly for background job queues, and its advanced features sit in a paid Pro tier, which the open-source-only rule excludes. Not a hosted service: you would rebuild misfire handling, persistence and clustering.
- **D14 · .NET 10 LTS.** It is supported until 14 November 2028 ([source](https://dotnet.microsoft.com/download/visual-studio-sdks)). .NET 11 is a Standard Term Support release due in November 2026 with 24 months of support ([source](https://www.herodevs.com/blog-posts/net-end-of-life-eol-dates-what-you-need-to-know)), so it ends at about the same time. Not .NET 11: a brand-new release with no support gain. Move to the next LTS when it ships.
- **D15 · Reference by name, qualified as `Feature.Element` across features.** Names are readable (Req 6), meaningful in diffs and match how BAs talk. The validator resolves every reference at load, so a missed rename fails fast; a CLI `rename` command updates references and adds the D6 hint. Not IDs: GUIDs in YAML are unreadable and force people and agents to look them up.
- **D16 · A schema version field from day one; upgrade tooling at the first breaking change.** One line in `app.yaml` now makes every later upgrade detectable, and upgraders cost nothing until a format breaks. Not "no versioning": once models live in several repositories, old and new files become indistinguishable.
- **D17 · YAML scenario tests, C# unit tests for extensions, a few browser smoke tests.** BAs own the model, so they need tests without code; a given/when/expect scenario is data, not logic. The runtime runs scenarios against a fresh SQLite database in CI, and Playwright smoke tests cover each page template. Not generated tests: they test the generator, not the intent. Not external only: developers would own every test.
- **D18 · In MVP: audit trail, localisation-ready labels, a row-level filter hook. Later: multi-tenancy, offline, export.** The rule is to include what is expensive to retrofit. An audit trail is cheap inside the command engine and serves your traceability goal. Label keys now spare touching every page later, and a filter hook spares redesigning the query engine.
- **D19 · Deferred: no targets for the MVP (13 November 2026).** Earlier note: Needed: concurrent users, largest table size and a response-time target. SQLite allows one writer at a time, so MVP targets should stay modest until PostgreSQL arrives.
- **D20 · A real internal app with three to five features, one workflow and one calculation, that is not business-critical.** Proposed exit criteria: a BA adds a feature without a developer; a developer adds a calculation without touching the platform; any running behaviour traces to a commit. If your portfolio management app is still active, its existing specs make it a strong candidate.
- **D21 · One dialect provider per database.** Differences between SQLite, PostgreSQL and SQL Server go beyond query SQL: value storage, column types, schema changes and returning new keys. Keeping them in one place per database means a new database adds a provider and no engine changes. Not per-concern switches on a provider name, which scatter one database over many files, and not an ORM, which hides the SQL that people must review. See [ADR-0021](../adr/0021-database-dialect-provider.md). Built: SQLite (walking skeleton) and PostgreSQL (change add-postgresql-dialect, 30 October 2026); one process serves one named data source.
- **D22 · Always soft delete.** The engine adds one condition to every query and an audit trail already records who deleted what, so the cost is small now and large to add after real data exists. Costs: partial unique indexes, a purge path for personal data, and `.sql` queries that must filter by hand. Not hard delete: nothing could be restored. See [ADR-0022](../adr/0022-soft-delete.md).
- **D23 · Implicit create, update and delete; events only when declared; the server enforces conditions.** Simple entities need no YAML for standard commands, and an explicit form exists where rules, handlers or events are needed. Making state fields change only by command stops a plain update from skipping the state machine. One condition, enforced on the server and reflected by the UI, avoids the browser-only rules that platforms such as ServiceNow must repeat on the server. See [ADR-0023](../adr/0023-standard-commands-and-conditions.md).
- **D24 · Buttons follow state and role; views are reusable filters.** Listing buttons per page repeats what the model already knows and creates actions that can never apply. Views replace one near-duplicate query per state and fit the existing allow-list of user filters. Not scripted conditions on actions: they become a hidden programming language. See [ADR-0024](../adr/0024-ui-actions-and-views.md).
- **D25 · Multi-step approvals as platform records.** Approvals are a common need that ServiceNow models as one record per approver and step. Ordered steps, role-based approvers, a `when` condition and escalation cover the pilot; anything more is a C# resolver. Not a visual flow designer, which is a new DSL. Each decision commits in one transaction with its on-approved command, so a failure rolls everything back. Escalation is built: adds approvers once; delegation stays out of MVP. See [ADR-0025](../adr/0025-multi-step-approvals.md).
- **D26 · Ports in the application model, adapters in the infrastructure model.** A command handler has to call a payment or carrier service, but the application model may not reference infrastructure. A named port in the application model, bound to an adapter in infra, satisfies both. This amends the extension table, which listed connectors under the infrastructure model. See [ADR-0026](../adr/0026-connector-ports-in-application-model.md).
- **D27 · A generic notification mechanism; in-app only in the MVP.** People must be told when something needs them, and teams will want email, Teams, Slack or Discord later. Rules (who is told what) are configuration in the application model; channels are adapters, so a new channel is an extension and a binding. Notifications are stored with the business change, so a rolled-back change sends nothing. Not hard-coded in-app: every later channel would reshape the sending code. Not email only: it needs mail infrastructure on day one. See [ADR-0027](../adr/0027-notifications.md).

- **D28 · Logical values first; language and database adapters implement their contract.** Record identity is user-definable, with UUID as the default value type and UUIDv7 as its default generator; references retain their target entity's identity domain. Scalar widths, exactness, transport forms, temporal precision and named-zone behavior are explicit. Custom mappings must declare supported operations and key eligibility; unsupported or lossy mappings are rejected. `rune` is not a separate primitive. See the [approved contract](#logical-types-and-entity-identity-d28); implementation requires its own OpenSpec change and migrations.

## Risks

The largest risk is scope: with every application concept in the MVP, the first usable release comes late unless each phase ends in a working app.

| Risk | Why it matters | Mitigation |
| --- | --- | --- |
| MVP scope | Answer 8 puts every concept in the MVP, so the first release is far off | Vertical slices with a gate each; a pilot app from Phase 1 (D20) |
| YAML drifts into a hidden DSL | Conditions and expressions creep in, breaking answers 5 and 7 | Settle D2 early; review every new schema keyword; anything with logic goes to C# |
| Runtime interpretation is harder to debug | No generated code to step through | Request traces name the YAML element and file:line that ran; metamodel built once at startup |
| Runtime templates render unstyled | Tailwind emits CSS only for class names it sees at build time | Spike D8 in Phase 0 |
| SQL dialect drift | SQLite's limited ALTER TABLE forces table rebuilds that PostgreSQL and SQL Server do not need | Dialect boundary from day one; PostgreSQL provider built 30 October 2026 and its tests run when `KARU_TEST_POSTGRES` is set; add PostgreSQL to CI once Phase 2 starts |
| BAs struggle with Git and YAML | Errors and merge conflicts slow configuration work | Schemas in the editor, `validate` in the CLI, decision D11 |
| Agent changes are hard to review | Agents can produce many changes quickly | Required review, CODEOWNERS, model and migration checks in CI, agent identity on commits |
| Open-sourcing later | Internal shortcuts leak into the platform | Keep the platform and internal apps in separate repositories; choose a licence before publishing |
| A commercial dependency slips in | Breaks the open-source-only rule and blocks the later open-source release | Licence check in CI fails the build; open-core tools with paid tiers are excluded at selection |
| Approvals grow into a workflow engine | Escalations, delegation and parallel groups push logic into YAML | Ordered steps and roles only (D25); anything else is a named C# resolver; no visual designer |
| Soft-deleted personal data | Records stay in the database after a delete | A purge or anonymise operation for customer data, decided before the pilot holds real customers |
