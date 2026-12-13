# Pilot target model (draft for review)

The back office of the consumer-electronics web shop (ADR-0020) written out completely as Karu YAML:
five features, 11 entities, 20 commands, 4 state machines, 2 multi-step approvals, events, queries, views,
permissions, scenario tests and the infrastructure files. It is the **target** that each OpenSpec change builds toward.

**Status: design target.** Many language features now run in `samples/backoffice`, including references,
children, value objects, approvals, jobs, connectors, OIDC and executable scenarios. This full five-feature
pilot still has target syntax and unbuilt business extensions; it is not a runnable application.
The order scenarios use the supported scenario grammar and their contextual names are tested against
a projection of these declarations. That check does not build the missing contracts or validate/run
the full pilot. Use `samples/backoffice` for executable examples.

## Layout (ADR-0001)

```text
app.yaml                          manifest, features, roles, defaults
features/catalogue/               Brand, Category, Product + lifecycle
features/customers/               Customer, CustomerAddress, Address (value object); no UI file (default UI, ADR-0007)
features/inventory/               StockItem, StockMovement; reacts to order and return events
features/orders/                  Order, OrderLine; 6 commands; scenarios; developer SQL report
features/returns/                 ReturnRequest, ReturnLine; refund through a payment port
infra/                            datasources, identity, connectors, jobs
```

## Conventions used

- PascalCase for elements, camelCase for fields, `Feature.Element` across features (ADR-0015).
- Field rules: `required unique min max pattern default precision scale values`; `requiredWhen` takes a
  structured condition (ADR-0002). Same grammar for `where`, `visibleWhen` and `readonlyWhen`.
- A command that changes state declares `transition: { from, to }` (`from` may be a list). The entity's
  `stateMachines` entry is only the list of allowed moves. The validator checks that every command
  transition is an allowed move and that every allowed move has at least one command. If an entity has more
  than one state machine, the command adds `field:` to say which one.
- Create, update and delete exist for every entity without being written (permissions `create`, `update`,
  `delete`). An entity may declare an explicit command with `kind: create | update | delete` to attach rules,
  a handler or `emits`; it still uses the same permission entries.
- **No events unless declared:** create, update and delete emit an event only when the command lists it in `emits`.
  The audit trail records every change regardless.
- State fields (those with a state machine) are read-only to plain update. They change only through a command
  with a `transition`, and start at their `default` on create.
- `availableWhen` (is this command allowed now) and `readonlyWhen` (is this entity, child collection or field
  editable now) take structured conditions and are **enforced on the server**. The UI only reflects them.
  The UI file keeps presentation conditions only (`visibleWhen`).
- Delete is always soft. The platform adds `deletedAt` to every entity (after `id`; reserved name, never
  written in YAML). Compiled queries, counts, lookups and uniqueness checks see only live records
  (`deletedAt` is null), and the engine adds this before the row filter. Deleting a root soft-deletes its
  children, and a record that live records still reference cannot be deleted. Unique fields become unique
  among live records only (partial unique index). Developer `.sql` queries must add the condition themselves.
- Every contract (`calculation rule commandHandler eventHandler rowFilter`) is declared in the feature that
  owns it, with input and output types, and implemented by a C# class of the same name (ADR-0004/0005).
- The UI files hold overrides only: pages, columns, filters, views, sections, navigation. No CSS classes.
- **Buttons are not listed per page.** The renderer shows, for each record, the create, edit, delete and
  command buttons that its state, the user's role and `availableWhen` allow: row buttons on lists, header
  buttons on the detail page. A feature's `actions:` block carries hints only (`intent: primary | neutral |
  danger`, `confirm`, `placement`, `hidden`); a command with `input` opens a dialog built from that input.
  The detail page also draws the state machine as a progress bar and lists related records (children and
  reverse references), all by default.
- **Views** are named filter presets on a list page (`views: { Drafts: { where: ... } }`). They use the
  condition grammar and may use only the page's `userFilters`, so the query engine's allow-list still holds.
  Navigation points at a page and a view: `{ page: OrderList, view: Drafts }`. One query per list page,
  many views; queries for lookups, reports and related lists stay separate.
- **Approvals** follow ServiceNow's approval records: `approvals:` declares ordered steps (approvers by role,
  rule `any`, `all` or `{ atLeast: n }`, optional `when` and `escalate`). Entering the trigger state creates
  one Approval row per approver and step in the platform table `karu_approval`. Approvers decide in a
  platform page "My approvals" and in the Approvals list on the record. When the last step approves, the
  platform runs `onApproved` as the system; the first rejection runs `onRejected` with the approver's
  comment as `$comment`. Those commands have the permission `[System]`, so no user runs them directly.
  Moving the record out of the trigger state (for example a cancel) cancels pending approvals.
  The whole decision commits in one transaction, including the on-approved command; any failure rolls it back.
- **Notifications** (ADR-0027): `notifications:` rules say which event notifies whom (`to: { role | approvers | requester }`)
  with a localisation-ready message. Channels are C# adapters bound in `infra/notifications.yaml`; the MVP uses
  `inApp` (and `log` in development). Notification rows are written in the same transaction as the change; other deliveries are sent by a worker after the commit.
- **Connectors** (ADR-0026, built in add-connector-ports): the application model declares ports with operations and the handler contracts that `uses` them; `infra/connectors.yaml` binds adapters. A port call runs inside the command's transaction, so it has a timeout of 1 to 30 s.
- Labels, plurals and enum texts are computed from names; `label:` overrides when needed (ADR-0018).

## What is new compared with what runs today

The executable `samples/backoffice` now also demonstrates `add-backoffice-shell`: the activity bar, collapsible navigation panel, title and commit/roles status bars, global semantic components, and first-paint light/dark/system selection. Catalogue uses `icon: package`; Customers uses `icon: users` in a navigation-only `customers.ui.yaml`, leaving its list/create/detail pages computed. Catalogue's seven items, Customers' position and generated Approvals fallback are unchanged. The draft layout above still describes this target folder, not the sample's current file inventory.

The sample selects `theme: backoffice` in `app.yaml`. Its `themes/backoffice/theme.css` overrides primary variables with unlayered `:root` and `[data-theme="dark"]` blocks. Runtime `/theme.css` is validated and uncached: valid CSS edits need a browser reload only; changing the selected name in the manifest needs a runtime restart. The renderer owns `color-scheme`, component/layout definitions and the browser's mode preference. `karu validate samples/backoffice` checks the restricted [theme format](../model-theme-format.md); CLI/API UI metadata exposes icons, not CSS or theme paths. The committed sample and default palettes have computed browser contrast tests, not a promise of automatic contrast validation for arbitrary branding. Built by add-backoffice-shell (archived 2026-11-17).

Inventory was built in the sample at the MVP gate (2026-11-21, branch `feat/mvp-gate`): `StockItem` with `movements`, an `Inventory` group with `icon: warehouse`, four scenarios and the developer's stored `available` (`AvailableStock`). It is kept out of the committed sample, because the platform tests pin the two-feature sample; this folder's `features/inventory/` stays the target.

| Area | Keywords | Built in |
| --- | --- | --- |
| References, children | `ref`, `children`, paths such as `brand.name` | `ref` and paths built (add-references-and-queries); `aggregate: true` and `children` (child collections inside the root's body, nested grids on the detail and create pages, `readonlyWhen` on a collection, soft-delete cascade) built (add-children-and-value-objects, 2026-11-10; the sample's `Customer` with `addresses`) |
| Value objects | `valueObjects`, `value:` | built (add-children-and-value-objects, 2026-11-10): flattened `<field>_<part>` columns, part-level rules and errors (`billing.city`), one fieldset in the renderer; the sample's `Address` |
| Queries | `queries` (`select`, `where`, `orderBy`, `params`, `sql`, `unfiltered`) | `select`, `where`, `orderBy` built (add-references-and-queries); `params` (typed or `ref`, `required`, `{ param }` in `where`, `p.<name>` on the API) and `sql` (`<File>.<dialect>.sql`, `columns`, `reads`, `unfiltered`, `maxRows`, a Manager-only permission, read-only sessions, startup column check) built (add-sql-queries, archived 2026-11-16; the sample's `AllProducts` `maxPrice` and the `BrandSummary` report). The pilot's `parameters:` grid key is not built: the form shows the query's parameters. Not built: enum, `in`-list and job parameters |
| Commands, state | `commands` (`input`, `rules`, `handler`, `sets`, `emits`), `stateMachines`, `events`, `subscribers` | `commands` (`on`, `transition`, `field`, `availableWhen`, `input`, `sets` with the tokens `$input.<name>`, `$now` and `$user`) and `stateMachines` built (add-commands-and-state-machines); `rules` built (add-extension-sdk); `handler`, `emits`, `events` and `subscribers` built (add-handlers-and-events; subscribers run in the command's transaction, [ADR-0028](../../adr/0028-same-transaction-event-subscribers.md)) |
| Access | `roles`, `permissions`, `rowFilter` | `roles` and `permissions` (entity `read`, `create`, `update`, `delete`; command role lists; deny by default once roles are declared) built (add-commands-and-state-machines); `rowFilter` built (add-conditions-audit-row-filter, 2026-11-11; the sample's `ProductsForRole`) |
| Extensions | `contracts`, `ports`, `uses` | `contracts` built with the kinds `calculation`, `rule` (add-extension-sdk), `commandHandler` and `eventHandler` (add-handlers-and-events), `approverResolver` (add-approvals-engine) and `rowFilter` (add-conditions-audit-row-filter), and `reads` as a declaration; `ports` (kind `connector`, `operations` with `input` and `output`) and `uses` on a `commandHandler` built (add-connector-ports, 2026-11-13; the sample's `Customers.TaxRegistry` and `CheckTaxNumber`); typed port clients not yet |
| Field options | `computed`, `stored`, `requiredWhen`, `readonlyWhen`, `pattern`, `default`, `renamedFrom`, `audit` | `default` (enum fields only) and entity-level `readonlyWhen` built (add-commands-and-state-machines); `computed` and `stored` built (add-extension-sdk, 2026-11-02; the sample's `Product.premium`); `renamedFrom` on entity fields built (add-alter-migrations, 2026-11-02; the migration generator renames the column); `readonlyWhen` on child collections built (add-children-and-value-objects); `requiredWhen` and `readonlyWhen` on fields built (add-conditions-audit-row-filter, 2026-11-11; the sample's `Customer.taxNumber` and `Product.price`); audit is built as a platform trail written by the command engine, with no per-field `audit:` option; `pattern` not yet |
| Standard commands | `kind` (create, update or delete), `availableWhen` | built (add-commands-and-state-machines): implicit create, update and delete, the explicit `kind` form with `availableWhen` (not on create), delete as a soft delete refused while referenced, per-record `_actions`; `rules` on the explicit create and update forms built (add-extension-sdk; not on delete yet); `handler` and `emits` on the explicit create, update and delete forms built (add-handlers-and-events) |
| UI | `*.ui.yaml` pages, `views`, `visibleWhen`, `parameters`, `actions` hints, `navigation`, `icon` | `*.ui.yaml` pages (`list` and `detail`; grid `query`, `columns`, `userFilters`; form `sections`) and `navigation` built (add-ui-overrides); `actions` hints (`intent`, `confirm`, `hidden`) built (add-commands-and-state-machines); `views` on list pages (`where` only, on the page's `userFilters`) and navigation items with a `view` built (add-views); a navigation group's `icon` from a fixed list built (add-backoffice-shell, 2026-11-17; the sample's `package` and `users`); `visibleWhen`, `parameters`, `placement` hints not yet |
| Approvals | `approvals` (`trigger`, `steps`, `rule`, `when`, `escalate`, `onApproved`, `onRejected`), permission `[System]`, token `$comment` | `approvals` (`trigger`, `steps` with role or resolver approvers, `rule`, `when`, `onApproved`, `onRejected`), permission `[System]` and token `$comment` built (add-approvals-engine, 2026-11-06; decisions over the API); the My approvals page, the record Approvals list and the decision dialog built (add-approvals-ui, 2026-11-09; the sample's `ProductApproval`); `escalate` built (add-jobs-and-escalation, 2026-11-14: `after` an ISO 8601 duration, `to` a role; adds approvers once, ADR-0025; the sample's `ManagerReview` escalates after P2D to `Admin`, owner.dev) |
| Notifications | `notifications` (`trigger`, `escalated`, `to`, `message`, `channels`), `infra/notifications.yaml` | `notifications` (`trigger` on an event or an approval `requested`, `decided` or `completed` with an optional `step`; `to` with `role`, `approvers` or `requester`; `message`; `renamedFrom`) and `infra/notifications.yaml` (`channels`, `defaults`) built (add-notifications, 2026-11-12); `channels` on a rule is left out (layer rule), `escalated` built (add-jobs-and-escalation, 2026-11-14; `approvers: true` means the added approvers) |
| Infrastructure | identity `provider`, connector `bindings`, `settings`, `setting`, `secret`, `jobs` | `infra/identity.yaml` `devIdentity` (development only) built (add-commands-and-state-machines); `infra/connectors.yaml` `bindings` (`adapter`, `settings` as `{ setting: ... }` or `{ secret: ... }`, `timeout`) built (add-connector-ports, 2026-11-13; the sample binds `FakeTaxRegistry`, `HttpTaxRegistry` is one `adapter` line away); `infra/jobs.yaml` `jobs` (`schedule: { cron }` with a seconds field, UTC; `contract`) and `contracts` of `kind: job` with `queries` and `commands` built (add-jobs-and-escalation, 2026-11-14; Quartz 4.7.3, in-memory store, no overlap, no catch-up, `karu_job_run`; the sample runs `NightlyPremiumRefresh`); identity `provider` (`kind: oidc` with `authority`, `clientId`, `clientSecret` lookups, optional `scopes`, `rolesClaim`, `nameClaim` and `claimMapping`, an `IdentityAdapter` class) built (add-oidc-sign-in, 2026-11-15; each app chooses its provider, OpenIddict for development; the sample declares one beside its `devIdentity`; roles stored in `karu_user_role`; [ADR-0012](../../adr/0012-identity-oidc.md)) |
| Themes | `theme` in `app.yaml`, `themes/<name>/theme.css` | built (add-backoffice-shell, 2026-11-17): custom-property overrides in `:root` and `[data-theme="dark"]`, served at `/theme.css`, checked by `karu validate`; the sample's `backoffice` theme |
| Tests | `scenarios` | built (add-scenario-tests, archived 2026-11-20): optional per-feature files, KARU328 name validation, `karu test` with private migrated SQLite databases and real engines; executable catalogue/customer examples in `samples/backoffice` |

## Decided during review

Recorded as ADRs 0021 to 0027 in [../../adr/](../../adr/README.md).

- A command declares its own `transition`; the state machine only lists allowed moves.
- Delete is always soft (`deletedAt`); see Q14 for the consequences.
- Create, update and delete are implicit, with an optional explicit command form; events only when in `emits`.
- State fields change only by command; `availableWhen` and `readonlyWhen` are server-enforced app-model keywords.
- Views (reusable named filters) replace one query and page per state. No page-level `actions` lists; buttons
  follow state and role, and a feature-level `actions` block holds hints only.
- Multi-step approvals work like ServiceNow approval records (see Conventions).
- Approvals complete in one transaction and use generic normalised tables (ADR-0025, platform-tables.md).
- Notifications are generic with pluggable channels; in-app only for the MVP (ADR-0027).
- Connector contracts live in the application model; infrastructure only binds adapters (ADR-0026).

## Questions for your review

Most important first. Each is a place where the design plan or an ADR is silent, ambiguous or in
tension, found while writing these files.

1. ~~Where are connector contracts declared?~~ **Resolved ([ADR-0026](../../adr/0026-connector-ports-in-application-model.md)):**
   in the application model, as ports; `infra/connectors.yaml` only binds adapters to them. **Still open:**
   data providers (non-SQL sources) probably follow the same rule; deferred until a feature needs one (Q23).
2. ~~Who owns the command-to-transition binding?~~ **Resolved:** the command, as in the plan's sketch
   (`transition: { from, to }`). The state machine is only the list of allowed moves.
3. **Value objects:** `value: Address` stored as flattened columns (`billing_line1`, ...). Alternatives: a JSON
   column or a separate table. Flattened keeps queries and migrations plain SQL.
   **Settled and built (change add-children-and-value-objects, 2026-11-10):** flattened columns, as proposed. The
   sample's `Address` is used by `Customer.billing` and `CustomerAddress.address`; a part is read, validated and
   reported as `billing.city`; a value field is never a default list column.
4. ~~**D2 cannot compare two fields or do arithmetic.** "Low stock" means `onHand - reserved <= reorderLevel`.
   This draft stores calculated values (`stored: true`) and filters on a stored bool (`lowStock`). That
   needs a rule for when stored values are recalculated (on save of the aggregate?) and how stale values are
   avoided when a referenced record changes. The alternative is a field-to-field operator, which moves
   toward a DSL.~~ **Settled and built (change add-extension-sdk, 2026-11-02):** calculated values are C# calculations behind
   `contracts`, and a field declares `computed: <Calculation>` and optionally `stored: true`. A stored field is a
   nullable column, recalculated on every save of its own record in the same transaction, so queries, filters and
   views can use it; a field that is not stored is calculated on read and may not appear in queries, conditions,
   user filters or views. Stated limits: a stored value is not recalculated when a referenced record changes, and
   rows that exist when the field is added keep NULL until they are next saved. The sample's Product has
   `premium` (stored, from `IsPremium`).
5. ~~**`sets` tokens** (`$input.reason`, `$now`, `$user`) are the only expression-like thing in the files. Is
   a fixed three-token list acceptable, or should every assignment be a C# handler?~~ **Resolved
   (add-commands-and-state-machines, [ADR-0023](../../adr/0023-standard-commands-and-conditions.md)):** the fixed
   three tokens. `sets` takes exactly `$input.<name>` (a declared input of the same type), `$now` (date or datetime
   fields) and `$user` (string fields, only when roles are declared); anything else is a load error. An assignment
   that needs logic goes to a command handler (`handler:`, built in change add-handlers-and-events).
6. ~~**Rules that read other features' data** (`StockIsAvailable` reads inventory, `WithinCreditLimit`
   reads customers) create hidden dependencies. Proposal: a contract may declare `reads: [Inventory.StockItem]`
   so the validator can check layer rules and cycles. The draft has no cycles today.~~ **Settled and built (change add-extension-sdk, 2026-11-02):** as proposed. A contract may declare
   `reads: [<Entity>, ...]` (application-model entities only, possibly of other features); the validator checks it
   for layer rules and feature cycles. It is a declaration only: an extension still receives only its input record,
   and a data-read API for `reads` is left to a later change. Rules attach with `rules: [...]` to entities and
   commands and fail with 422 code `rule`; the sample's Product has `PremiumNeedsWarranty`.
7. ~~**Developer SQL and the row filter** (`SalesByBrand` skips `rowFilter`).~~
   **Resolved (change add-sql-queries, archived 2026-11-16):** a `sql` query is never filtered; it must say `unfiltered: true` when it reads an entity with a row filter and needs an explicit role list in `permissions` (deny by default); the sample's `BrandSummary` reads the row-filtered Product with `unfiltered: true` and `[Manager]`. Developer SQL adds `deleted_at IS NULL` itself (ADR-0022) and runs in a read-only session. Still open: a separate read-only database login, and the pilot's `parameters:` grid key (not built; the form shows the query's parameters).
8. ~~**Event subscribers:** the draft assumes in-process, after the command commits. If a subscriber fails
   (stock reservation), the order is already approved. Decide between same-transaction subscribers and a
   stored event queue (outbox) before the first subscriber is built.~~ **Settled and built
   ([ADR-0028](../../adr/0028-same-transaction-event-subscribers.md), change add-handlers-and-events, 2026-11-03):**
   subscribers run synchronously inside the emitting command's transaction, after its write, in model order. Their
   writes (create a record, run a custom command, both in the subscriber's own feature) go through the normal
   pipeline, nested events up to 5 levels deep. Any failure rolls back everything, the command included: a refusal
   answers 422 `subscriber`, an exception 500 `extensionFailed`. Subscribers make no external calls. The outbox
   (events stored in the transaction, delivered after commit with retries) is the named exit. The sample's
   `RecordPriceChange` records a `PriceChange` for each `ProductRepriced`.
9. **`Product.category` was an enum in the running skeleton**; here it is a reference to `Category`.
   Changing a field's type is not a supported migration yet (only new tables are), so this waits on
   alter-column migrations or is done by recreating the table in development.
   **Settled for development (change add-references-and-queries):** the sample's migrations were regenerated
   from an empty schema and the dev database is recreated.
   **Settled for alter migrations (change add-alter-migrations, 2026-11-02):** `karu migrations add` now writes
   alter scripts for type changes of existing fields. Enum to reference gets a `karu_review(...)` placeholder that
   the reviewer replaces with a lookup of the category id by name, and existing rows are kept.
10. ~~Navigation mixes pages and entity names~~ (`items: [ProductList, Brand, Category]`). **Settled
    ([ADR-0024](../../adr/0024-ui-actions-and-views.md), change add-ui-overrides):** entity names are allowed in
    navigation and mean the entity's default list page; pages and `{ page: <Page> }` items can be mixed with them.
11. ~~**Settings and secrets** are written as `{ setting: Name }` and `{ secret: Name }`, resolved by the
    runtime from environment or user secrets. This is a lookup, not string interpolation.~~ **Settled and built (change
    add-connector-ports, 2026-11-13; [ADR-0026](../../adr/0026-connector-ports-in-application-model.md)):** `{ setting: "TaxRegistry:BaseUrl" }`
    reads .NET configuration and `{ secret: TAX_REGISTRY_API_KEY }` reads an environment variable (in Development also the user
    secrets store `karu-<app name>`). It is a lookup, never string interpolation and never a literal. A missing value stops startup (KARU709,
    naming the setting, not its value). Only the settings the bound adapter declares are needed; `karu validate` checks syntax without resolving values.
12. **Money in SQLite** is REAL (decided in the walking skeleton). Stored totals such as `Order.total`
    sum lines in C#, not in SQL, so they stay exact to two decimals; reports that `SUM` in SQL are not.
13. **`on:` is a boolean in YAML 1.1.** Tools that read YAML 1.1 (PyYAML, some editors) turn the key `on`
    into `true`, and values such as `yes`/`no` too. The validator spike's workspace settings already select
    YAML 1.2, where `on` is plain text, and YamlDotNet read it correctly there. Keep YAML 1.2 mandatory
    (state it in the agent guide and the editor settings), or rename the key (`entity:`) to remove the trap.
    **Decided (2026-11-13):** YAML 1.2 is mandatory and `on:` keeps its name. The agent guide and editor settings still need to say so.

14. **Soft delete consequences** (decided: always soft delete with `deletedAt`):
    - The walking skeleton's table and unique index on `sku` have no `deletedAt` and a plain unique index.
      Adding the column and replacing the index needs alter-column and index migrations, which only exist
      for new tables today (same blocker as Q9). SQLite, PostgreSQL and SQL Server all support partial
      (filtered) unique indexes, so the dialect providers can emit `UNIQUE ... WHERE deletedAt IS NULL`.
      **Settled for development (change add-references-and-queries):** every table now has `deleted_at` and
      partial unique indexes, by recreating the dev database.
      **Settled for alter migrations (change add-alter-migrations, 2026-11-02):** alter-column and index
      migrations are built: columns are added, dropped, renamed and converted with existing rows (soft-deleted
      ones included) kept, and partial unique indexes are created and dropped as `unique` changes.
    - Personal data: a soft-deleted customer is still stored. If erasure requests apply, Customer needs a
      purge or anonymise operation (an admin-only command or job that really removes or blanks the row). The
      audit trail must not keep the erased values either.
    - Restore: is an Admin-only `Restore` command wanted, or are deleted records recoverable only through SQL?
    - Only `deletedAt` is stored. Who deleted a record is in the audit trail, not on the row.
      **Erasure-ready trail (change add-conditions-audit-row-filter, 2026-11-11):** the audit trail is built with one row per changed field (old and new value), so a purge can blank a field's values later; the purge itself is not built.

15. ~~Approvals: platform table and generic record link.~~ **Resolved ([ADR-0025](../../adr/0025-multi-step-approvals.md),
    [platform-tables.md](../platform-tables.md)):** generic normalised tables (registries of entity types and
    approval definitions, request, step, assignment) that fit any entity type; the record is referenced by
    definition and record id, with no foreign key.
16. ~~A failing on-approved command.~~ **Resolved (ADR-0025):** the last decision, the on-approved or on-rejected
    command, the audit entries and the notification rows commit in one transaction. If anything fails, all of
    it rolls back and the approver sees the error; the approval stays pending. An Admin can cancel a stuck approval.
17. ~~Notifications.~~ **Resolved ([ADR-0027](../../adr/0027-notifications.md)) and settled as built (change
    add-notifications, 2026-11-12):** a generic mechanism. Rules in the application model (`notifications:`), channels
    as adapters bound in `infra/notifications.yaml`. The MVP delivers in-app only (plus a log channel for
    development, refused outside Development); email, Teams, Slack and Discord come later as adapters. The sample
    tells the Managers when a product awaits approval (`ProductAwaitsApproval`).
18. ~~Approver resolution beyond roles.~~ **Settled and built (change add-approvals-engine, 2026-11-06):** `approvers: { role: Manager }`
    covers the pilot, and the backoffice sample uses role steps (ProductApproval, ManagerReview followed by
    FinanceReview, both `any`, publishing after both approve; add-scenario-tests). "The customer's account manager" or "the requester's manager" is a contract of kind
    `approverResolver` (`approvers: { resolver: AccountManagerOf }`) in C#, returning stable subjects of persisted,
    configured users; the sample needs none. Delegation and reassignment stay out of the MVP: an assignment whose
    approver lost the role or left is resolved by cancelling the run (an authorized state exit or an Admin soft delete),
    not by handing it to someone else. Rejection has no resubmit; a later genuine re-entry of the trigger state starts
    a new run.
19. **Escalation — resolved and built:** (`escalate: { after: P3D, to: { role: Admin } }`) uses an ISO 8601 duration and is carried
    out by a platform job (Quartz, ADR-0013). Settled and built (change add-jobs-and-escalation, archived 2026-11-14,
    ADR-0025): escalation adds the role's users as extra approvers, it does not reassign. It happens once per step,
    in one transaction with the `Escalated` audit entry and the `escalated` notifications; an escalation approver
    decides alone (approving at once whatever the rule); when nobody can be added the step is retried each minute;
    runs of an older model commit are not escalated; My approvals is shown to the escalation role. Still open:
    repeated or multi-level escalation, a renderer marker for escalation assignments, and anything more elaborate
    (several parallel groups inside one step) until a real case.
20. **Views and permissions.** A view only narrows what the user may already read, so no extra check is
    needed. Views are built (change add-views): `where` on the page's `userFilters`, navigation items with a
    `view`, the `view` parameter of `/api/list`, and a view picker on the list page. Still open: per-view default
    sort (`orderBy` in the view?), a view `label:` override, count badges in navigation, and user-saved personal
    views (out of MVP).
21. **Notification details.** Open points after add-notifications: which channel is the first external one (email?)
    and how its settings and secrets are written, per-user channel preferences, digests, a delivery admin view for
    `Failed` rows, choosing channels per rule without naming infrastructure in the application model, retention of
    read notifications, and whether a message can carry a one-click approve link (not in the MVP).
    **Decided (2026-11-13):** email is the first external channel (after the MVP, D27); notifications stay on their own
    My notifications page, and read notifications are kept, with no retention purge. The other points stay open.
22. ~~**Message placeholders** (`{number}`, `{total}`) are plain substitution of the triggering record's fields.~~
    **Settled and built (change add-notifications, 2026-11-12):** the text is rendered once, when the notification is stored, from
    `id`, the record's stored scalar fields and value parts (`{billing.city}`), in the API text form (decimals with their
    scale, ISO dates), and is never rendered again; the record is also linked. Still open: formats in the recipient's
    language (ADR-0018), which wait for localisation.
23. **Data providers — still open:** non-SQL query sources are expected to follow ADR-0026 and be declared as
    ports in the application model. Deferred until a feature needs one; confirm the contract then (also Q1).

## Suggested build order (one OpenSpec change each)

1. **References and queries (done, archived 30 October 2026):** `ref`, lookups, `queries` with `select/where/orderBy`, Brand/Category/Product.
2. **UI overrides (done):** `*.ui.yaml` pages, detail template, navigation (change add-ui-overrides). Children grids
   followed with step 7 (change add-children-and-value-objects).
3. **Commands and state machines (done, archived 1 November 2026):** `commands`, `stateMachines`, `permissions`, dev
   identity, default buttons by state and role, `actions` hints (change add-commands-and-state-machines).
4. **Views (done, archived 1 November 2026, change add-views):** `views` on list pages and navigation entries that use them.
5. **Extensions (done, changes add-extension-sdk and add-handlers-and-events):** contracts, calculations (computed and
   stored fields), rules, the Extension SDK and its test helpers (Q4, Q6), then command handlers, events and
   same-transaction subscribers (Q8, [ADR-0028](../../adr/0028-same-transaction-event-subscribers.md)).
6. **Approvals (done, changes add-approvals-engine and add-approvals-ui):** the approval platform tables, steps, My approvals
   page, system-run commands, cancel on leaving the state (Q18), and the transaction rule. Escalation (Q19) moved to step 8.
7. **Children and value objects (done, change add-children-and-value-objects, 2026-11-10; Q3), then `requiredWhen`, audit,
   row filter (done, change add-conditions-audit-row-filter, 2026-11-11; Q7 recorded as open for Phase 4, settled by change add-sql-queries, 2026-11-15).**
8. **Jobs, connectors, OIDC, escalation, notifications (done except external channels)** (Q19, Q21).
   The in-app part of notifications is done (change add-notifications, 2026-11-12: rules, platform tables, the channel contract,
   `inApp` and `log`, the bell and My notifications); connector ports are done too (change add-connector-ports, 2026-11-13: `ports`,
   `uses`, `infra/connectors.yaml`, adapters, settings and secrets; typed clients, client request ids, the outbox and data providers
   stay open); jobs and escalation are done too (change add-jobs-and-escalation, 2026-11-14: Quartz in-memory scheduler, `infra/jobs.yaml`, the run table, `escalate` and `escalated`; a persistent store, clustering, catch-up, a run admin view, a `System` requester so job commands can start approvals, and a renderer marker for escalation assignments stay open); OIDC is done (change add-oidc-sign-in, archived 2026-11-15: provider sign-in, cookie sessions, stored roles and the OpenIddict development server); external channels stay open (email first, after the MVP). Query parameters and developer SQL are done too (change add-sql-queries, archived 2026-11-16, Q7: `params`, `sql` files per dialect, `reads`, `unfiltered`, read-only sessions, the startup column check, the report template and the sample's `BrandSummary`; the pilot's `parameters:` grid key, enum and `in`-list parameters, job query parameters and a separate read-only database login stay open).
9. **Scenario tests (done, change add-scenario-tests, archived 2026-11-20):** `karu test <folder> [feature]`, positioned validation,
   fixed clocks, explicit persisted identities, direct fixture setup, normal engine steps and partial positive
   entity/approval/notification assertions. The executable backoffice sample has ManagerReview followed by
   FinanceReview. The full pilot remains a design target with unbuilt extensions.

For runnable authoring/build/run instructions see [the contributing guide](../../../CONTRIBUTING.md#model-scenarios)
and the [scenario format](../scenario-test-format.md). The order examples seed their dependencies and owned
lines, submit before deciding, and identify the record on every approval assertion. A successful delete
followed by a final refused delete is expressible; positive row assertions cannot prove the deleted row's
absence. Jobs, escalation clocks and external delivery workers are outside scenario runs. The referenced entities have declared unique selector keys. The full pilot's business contracts still
need implementation before its examples can execute.

Each change should add only the keywords it builds to the JSON Schemas, so the schemas stay the real
contract and the files here stay a plan.
