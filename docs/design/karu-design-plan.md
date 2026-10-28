# Karu — Design Plan

Oct 27, 2026 · @Karthick

## Summary

Karu (Tamil கரு, "core") is a .NET runtime that interprets version-controlled YAML models and serves a generic Angular web app, with no generated source code. Business analysts and product people configure applications in YAML. Developers write only C# extension libraries for logic, algorithms, data providers and infrastructure. Humans and AI agents both work through Git, so every change is traceable.

| Area | Decision for MVP |
| --- | --- |
| Execution | Runtime interpretation of the model; no code generation |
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
| Deployment | Local for MVP; containers later |
| UI model | Purely semantic; layout and breakpoints live in themes and templates owned by UI/UX designers or AI agents; one UI model for all platforms |
| Custom UI components | Not in MVP |
| Default UI | Generated from the UI model, which is based on the application model |
| File layout | One file per feature |
| Data access | SqlKata compiles queries to SQL; Dapper executes all SQL and maps platform models from persistence |
| Libraries | Open source only; no commercial licences or paid tiers |

All decisions, including questions 19 to 24 from the first round, are tracked under Decisions; 19 of 20 are made.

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

&#91;embedded content: onion mapping · 3 models, 1 runtime\]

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

The sketch below shows the intended density only. The final syntax is a Phase 1 deliverable, and decision D2 settles how conditions are expressed.

```yaml
# features/orders/orders.app.yaml (illustrative)
entities:
  Order:
    aggregate: true
    fields:
      number:   { type: string, required: true, unique: true, max: 20 }
      customer: { ref: Customer, required: true }
      status:   { type: enum, values: [Draft, Submitted, Approved, Rejected] }
      total:    { type: decimal, computed: OrderTotal }   # C# calculation
    children:
      lines: OrderLine
  OrderLine:
    fields:
      product:  { ref: Product, required: true }
      quantity: { type: int, required: true, min: 1 }

queries:
  OpenOrders:
    from: Order
    where: { status: [Submitted] }
    orderBy: [number]

commands:
  SubmitOrder:
    on: Order
    rules: [HasAtLeastOneLine]                          # C# rule
    transition: { from: Draft, to: Submitted }
    emits: OrderSubmitted

stateMachines:
  Order.status:
    Draft: [Submitted]
    Submitted: [Approved, Rejected]

permissions:
  Order: { read: [Sales, Manager], create: [Sales] }
  SubmitOrder: [Sales]

contracts:
  OrderTotal:        { kind: calculation, input: Order, output: decimal }
  HasAtLeastOneLine: { kind: rule, input: Order }
```

```yaml
# features/orders/orders.ui.yaml (illustrative)
navigation:
  - { label: Orders, page: OrderList }
pages:
  OrderList:
    template: list
    grid:
      query: OpenOrders
      columns: [number, customer, status, total]
      userFilters: [number, customer, status]
      actions: [SubmitOrder]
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
| Query engine | Turns query definitions plus user filters, sorting and paging into parameterised SQL |
| Rule engine | Runs field rules declared in YAML (required, min, max, length, pattern, unique) and C# rules by name |
| Workflow engine | Enforces state machines; each transition is bound to a command |
| Event dispatcher | Delivers domain events to subscribed C# handlers |
| Permission service | Enforces role grants on entities, commands and pages on the server; tells the UI what to hide |
| Metadata API | Serves the resolved UI model (navigation, pages, grids, forms, validation rules) for the current user's roles |
| Data API | Generic JSON endpoints for entities, named queries and commands |
| Job scheduler | Runs jobs declared in the infrastructure model (candidates: Quartz.NET or a hosted service; decision D13) |

Validation runs in two places. Field rules declared in YAML go to Angular for instant feedback and run again on the server. C# rules run on the server only, and their errors map back to fields.

## Data, queries and migrations

Queries are declared in YAML and compiled to parameterised SQL for each database dialect. Schema changes become pure SQL scripts that a developer or AI agent reviews before they run.

**Queries.** A YAML query names its source entity, fields (including fields reached through references), structured conditions, sort order and parameters. Developers can instead point a query to a `.sql` file with declared parameters and result columns. Grids declare which columns users may filter. The runtime accepts only those fields and a fixed operator set, and always binds values as parameters.

**Data access (decided, D3).** SqlKata compiles YAML queries into parameterised SQL for each dialect. Dapper executes all SQL, including developer-written `.sql` files, and maps the platform's own typed models, such as audit entries and the migration journal. Rows of YAML-defined entities come back untyped, and the runtime converts each value by its field type in the metamodel. Both sit behind a platform query-compiler interface, so SqlKata can be replaced if its maintenance stalls.

**Migration flow (decided, D6).**

1. Someone changes an entity in YAML.
2. The CLI compares the model with the last committed model snapshot.
3. It writes a SQL script per target dialect, such as `migrations/sqlite/0007_add_order_priority.sql`.
4. A developer or AI agent reviews the script and adds any data migration by hand.
5. A runner applies scripts in order and records them in a journal table (candidate: DbUp).
6. At startup the runtime refuses to serve if the model and the applied schema disagree.

MVP keeps one script set for SQLite. PostgreSQL and SQL Server each get their own script set later, because the scripts are pure SQL.

## Extension SDK

Developers write C# class libraries that implement contracts declared in YAML. The runtime discovers them, checks them against their contracts at load and calls them by name. The model stays readable and the code stays unit-testable.

| Extension kind | Contract declared in | Example |
| --- | --- | --- |
| Calculation (computed field) | Application model | `OrderTotal` |
| Rule (validation or transition guard) | Application model | `HasAtLeastOneLine` |
| Command handler (custom behaviour) | Application model | Approve with a credit-limit check |
| Domain event handler | Application model | Notify on submit |
| Data provider (non-SQL source) | Infrastructure model | Exchange rates from an API |
| External API connector | Infrastructure model | Payment or ERP service |
| Identity adapter | Infrastructure model | Map provider claims to roles |
| Scheduled job | Infrastructure model | Nightly reconciliation |

The SDK ships as a NuGet package with the contract interfaces and test helpers. Three questions shape it:

- **How code sees model data (D4).** Entities exist only as YAML, not as C# classes. Options: an untyped record API (`order.Get<decimal>("total")`); typed C# types generated from the model for extension projects only, never committed; or hand-written types the runtime maps by name and checks at load.
- **Where code runs (D5).** In-process loading is simplest and fastest. Out-of-process hosting adds isolation and is the same path future languages will use.
- **Future languages.** Contract inputs and outputs are kept serialisable as JSON from day one. A later Node, Python or Java host can then talk to the core over a wire protocol, Playwright-style, without changing contracts.

## UI runtime (Angular + Tailwind)

A single Angular 22+ app renders every page from the metadata API. The UI model says what is on a page; the Tailwind theme and page templates decide layout, breakpoints and look.

- **Shell.** Sign-in, navigation from the UI model, and routes built at runtime from the page list.
- **Page templates.** Proposed minimum set: list, detail and form. The final set is agreed with the UI/UX designer.
- **Grid.** Sorting, paging and user-defined filters on the columns the UI model allows. The grid component must be open source, such as Angular CDK table or AG Grid Community, never a commercial edition.
- **Form.** Data types map to input controls, references map to lookups, child collections map to nested grids.
- **Actions.** Command buttons appear only when the state machine and the user's permissions allow them.
- **Validation.** Field rules from YAML run in the browser; server-side rule errors map back to fields.
- **Theme.** Tailwind design tokens (colours, spacing, typography) live in `themes/` in Git, owned by designers or AI agents.

Two questions decide how this is built:

- **Default UI (D7).** It can be computed at runtime, with the UI model holding overrides only. Or it can be scaffolded into UI YAML once, committed, then edited. The first keeps files small; the second makes every screen visible in Git.
- **Template delivery (D8).** Templates can be Angular components compiled into the renderer, so a theme change means a rebuild. Or they can be loaded at runtime. Tailwind generates CSS only for class names it finds at build time, so runtime templates need a theme build step or a class safelist.

## Traceability and tooling

Git is the audit trail: every change is a commit with a named human or agent author, reviewed through a pull request, and the running app reports which commit it runs.

- **Review.** Branch protection and required review on model, theme, migration and extension changes.
- **Ownership.** A CODEOWNERS file per folder (proposal): BAs own `features/`, designers own `themes/`, developers own `extensions/` and `migrations/`.
- **Agent identity.** AI agents commit under their own identity, with a trailer naming the person who asked for the change.
- **Runtime stamp.** The runtime writes the model's commit SHA into logs and API responses, so any behaviour traces back to a commit.
- **Editor support.** A JSON Schema for each file type gives autocomplete and inline errors in VS Code, for BAs and agents alike.
- **CLI.** Commands such as `validate`, `diff`, `migrate`, `scaffold` and `run`, used locally, by agents and in CI.
- **CI.** Validate the model, check migrations match the model, fail on any dependency without an open-source licence, run extension tests, then build.
- **Agent guide.** A short conventions file in each app repository so agents produce valid models on the first try.

Decided (D11): BAs work in VS Code with JSON Schemas and Git for the MVP; a web editor is revisited after the pilot.

## MVP roadmap

The MVP lands after phase 5, and each earlier phase ends in a runnable app with a gate you can check.

&#91;embedded content: MVP roadmap · 6 phases, 6 gates\]

Answer 8 makes every concept MVP scope, so phases 1 to 4 are internal milestones. The gates are proposals for you to adjust. A pilot app (D20) should run from Phase 1 so each gate is tested against real requirements.

Phase 0 spikes:

- [ ] Data access: SqlKata and Dapper on SQLite and PostgreSQL, behind the query-compiler interface (D3)
- [ ] Extension typing and hosting: one calculation and one rule built each way (D4, D5)
- [ ] Angular renderer: one list and one form drawn from metadata, with a Tailwind theme build (D8)
- [ ] YAML schema and validator: one feature file with file:line errors shown in VS Code (D1, D2, D11)

## Decisions

Nineteen of twenty decisions are made, all as recommended below. Only D19 stays open: its scale targets are set with the pilot, the back office of a consumer-electronics web shop.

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
| D12 | Identity provider for MVP | Your organisation's OpenID Connect provider, plus a development-only fake identity; the provider is still to name | Phase 4 | Decided |
| D13 | Job scheduler | Quartz.NET | Phase 4 | Decided |
| D14 | .NET version | .NET 10 LTS | Phase 0 | Decided |
| D15 | Cross-references and safe renames (Q19) | By name, qualified as Feature.Element across features; a CLI rename command | Phase 1 | Decided |
| D16 | Model format versioning (Q20) | Schema version field from day one; upgrade tooling at the first breaking change | Phase 2 | Decided |
| D17 | Testing model logic (Q21) | YAML scenario tests, C# unit tests for extensions, Playwright smoke tests per template | Phase 2 | Decided |
| D18 | Cross-cutting scope (Q22) | MVP: audit trail, localisation-ready labels, row-level filter hook. Later: multi-tenancy, offline, export | Phase 0 | Decided |
| D19 | Scale and performance targets (Q23) | Users, record volumes, response times; set with the pilot | Phase 2 | Open |
| D20 | Pilot app and MVP exit criteria (Q24) | Exit criteria agreed: a BA adds a feature without a developer; a developer adds a calculation without touching the platform; running behaviour traces to a commit. Pilot: the back office of a consumer-electronics web shop (proposed features: catalogue, inventory, orders, customers, returns); the storefront comes later | Phase 0 | Decided |

## Recommendations

My preferences follow three tests: keep logic out of YAML, keep the MVP small, and keep every exit open. You accepted all of them on 27 October 2026; D19 stays open.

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
- **D19 · No preference; yours to set with the pilot.** Needed: concurrent users, largest table size and a response-time target. SQLite allows one writer at a time, so MVP targets should stay modest until PostgreSQL arrives.
- **D20 · A real internal app with three to five features, one workflow and one calculation, that is not business-critical.** Proposed exit criteria: a BA adds a feature without a developer; a developer adds a calculation without touching the platform; any running behaviour traces to a commit. If your portfolio management app is still active, its existing specs make it a strong candidate.

## Risks

The largest risk is scope: with every application concept in the MVP, the first usable release comes late unless each phase ends in a working app.

| Risk | Why it matters | Mitigation |
| --- | --- | --- |
| MVP scope | Answer 8 puts every concept in the MVP, so the first release is far off | Vertical slices with a gate each; a pilot app from Phase 1 (D20) |
| YAML drifts into a hidden DSL | Conditions and expressions creep in, breaking answers 5 and 7 | Settle D2 early; review every new schema keyword; anything with logic goes to C# |
| Runtime interpretation is harder to debug | No generated code to step through | Request traces name the YAML element and file:line that ran; metamodel built once at startup |
| Runtime templates render unstyled | Tailwind emits CSS only for class names it sees at build time | Spike D8 in Phase 0 |
| SQL dialect drift | SQLite's limited ALTER TABLE forces table rebuilds that PostgreSQL and SQL Server do not need | Dialect boundary from day one; add PostgreSQL to CI once Phase 2 starts |
| BAs struggle with Git and YAML | Errors and merge conflicts slow configuration work | Schemas in the editor, `validate` in the CLI, decision D11 |
| Agent changes are hard to review | Agents can produce many changes quickly | Required review, CODEOWNERS, model and migration checks in CI, agent identity on commits |
| Open-sourcing later | Internal shortcuts leak into the platform | Keep the platform and internal apps in separate repositories; choose a licence before publishing |
| A commercial dependency slips in | Breaks the open-source-only rule and blocks the later open-source release | Licence check in CI fails the build; open-core tools with paid tiers are excluded at selection |
