# Architecture Decision Records

MADR format. Source: [design plan](../design/karu-design-plan.md).

| ADR | Title | Status |
| --- | --- | --- |
| [0001](0001-feature-file-layout.md) | One YAML file per layer per feature | Accepted |
| [0002](0002-structured-conditions.md) | Structured conditions in YAML, named C# rules for anything more | Accepted |
| [0003](0003-data-access-sqlkata-dapper.md) | SqlKata compiles SQL, Dapper executes it, behind a query-compiler interface | Accepted |
| [0004](0004-extension-model-data-access.md) | Untyped record API first, typed C# from a Roslyn source generator in Phase 3 | Accepted; built (add-extension-sdk, add-typed-records) |
| [0005](0005-in-process-extensions.md) | Run extension code in-process behind one invoker interface | Accepted |
| [0006](0006-generated-sql-migrations.md) | Generate SQL migrations from the model diff; people or agents review | Accepted |
| [0007](0007-computed-default-ui.md) | Compute the default UI at runtime; UI YAML holds overrides only | Accepted |
| [0008](0008-template-delivery.md) | Layout templates as compiled Angular components; colours and typography as runtime CSS variables | Accepted; built (add-backoffice-shell, archived 2026-11-17: light and dark mode, model themes at `/theme.css`) |
| [0009](0009-domain-in-application-model.md) | Domain concepts live inside the application model | Accepted |
| [0010](0010-applying-model-changes.md) | Hot reload in development; restart with migrations in production | Accepted |
| [0011](0011-ba-authoring-vscode.md) | BAs author in VS Code with JSON Schemas and Git for the MVP | Accepted; VS Code check passed at the MVP gate (2026-11-21); app repository kit built (add-ci-and-governance). Open: a web editor after the pilot |
| [0012](0012-identity-oidc.md) | External OpenID Connect provider plus a development-only fake identity | Accepted; built (add-oidc-sign-in, archived 2026-11-15). Provider is each app's choice; OpenIddict for development. Open: provider logout, shared sessions/key ring, directory sync |
| [0013](0013-job-scheduler-quartz.md) | Use Quartz.NET as the job scheduler | Accepted; built in process (add-jobs-and-escalation, archived 2026-11-14: in-memory store, `infra/jobs.yaml`, UTC, no overlap, no catch-up). Open: persistent Quartz store, clustering, catch-up, run admin view |
| [0014](0014-dotnet-10-lts.md) | Target .NET 10 LTS | Accepted |
| [0015](0015-references-by-name.md) | Reference model elements by name, qualified as Feature.Element across features | Accepted |
| [0016](0016-model-format-versioning.md) | Schema version field from day one; upgrade tooling at the first breaking change | Accepted |
| [0017](0017-testing-model-logic.md) | YAML scenario tests, C# unit tests for extensions, Playwright smoke tests per template | Accepted; built (add-scenario-tests, archived 2026-11-20: `karu test`); all three run in CI (add-ci-and-governance) |
| [0018](0018-cross-cutting-scope.md) | MVP cross-cutting scope: audit trail, localisation-ready labels, row-level filter hook | Accepted |
| [0019](0019-scale-performance-targets.md) | Scale and performance targets | Deferred: no targets for the MVP |
| [0020](0020-pilot-app-exit-criteria.md) | Pilot app and MVP exit criteria | Accepted; exit criteria met at the MVP gate (2026-11-21, `feat/mvp-gate`). Next: the pilot with real users |
| [0021](0021-database-dialect-provider.md) | One dialect provider per database; engines stay database-neutral | Accepted |
| [0022](0022-soft-delete.md) | Every delete is a soft delete: a platform `deletedAt` field | Accepted |
| [0023](0023-standard-commands-and-conditions.md) | Implicit create, update and delete; transitions on commands; conditions enforced on the server | Accepted |
| [0024](0024-ui-actions-and-views.md) | Buttons follow record state and role; reusable views; the UI file carries hints only | Accepted |
| [0025](0025-multi-step-approvals.md) | Multi-step approvals as platform records declared in the application model | Accepted; built (add-approvals-engine, add-approvals-ui, add-jobs-and-escalation: escalation). Open: repeated escalation, delegation (out of the MVP) |
| [0026](0026-connector-ports-in-application-model.md) | Connector contracts are declared in the application model; the infrastructure model binds adapters | Accepted; connector ports built (add-connector-ports, archived 2026-11-13). Open: typed clients, client-supplied request ids, the outbox, data providers (when a feature needs one) |
| [0027](0027-notifications.md) | A generic notification mechanism with pluggable channels; in-app only for the MVP | Accepted; in-app and `log` built (add-notifications). `escalated` built (add-jobs-and-escalation). Email is the first external channel (after the MVP) |
| [0028](0028-same-transaction-event-subscribers.md) | Event subscribers run in the command's transaction; the outbox is the exit | Accepted |
| [0029](0029-release-distribution.md) | Release Karu as self-contained bundles per platform, plus the extension SDK as NuGet packages | Accepted; built (add-release-packaging: `.github/workflows/release.yml`). Registry follow-up: ADR-0039 (nuget.org) |
| [0030](0030-named-field-types-and-shorthand.md) | Named field types and a short field syntax, expanded to the long form before validation | Accepted; built (add-field-types) |
| [0031](0031-record-ownership.md) | Record ownership in the application model: `ownership` on an entity, enforced through the row-filter path | Accepted; built (add-record-ownership) |
| [0032](0032-idempotent-commands.md) | Idempotent commands: `idempotent: <input>` and a platform request table; replays run nothing | Accepted; built (add-idempotent-commands) |
| [0033](0033-collection-commands.md) | Collection keys and collection commands: `key` on a child collection, `collection: { name, action }` on a custom command | Accepted; built (add-collection-commands; amends ADR-0023) |
| [0034](0034-reference-snapshots-and-conditions.md) | Reference snapshots (`snapshot: <path>`, copied when the reference is set, then read-only) and reference conditions (`refWhen`, checked when the reference is set or changed) | Accepted; implementation pending (add-reference-snapshot) |
| [0035](0035-command-cascades.md) | Command cascades in YAML (`then:` with `run`, `forEach` and value bindings); chaining stays in C# handlers, made cheaper by typed handler data | Rejected (change 6, add-command-cascades, dropped) |
| [0036](0036-model-style-and-formatter.md) | One model style, enforced by `karu fmt`, and application-wide types; the format stays YAML | Accepted; built (add-model-format) |
| [0037](0037-row-filters-in-yaml.md) | Row filters in YAML (`rowFilter: { where, staff }`, staff and `System` see every record); rules in YAML and conditions that compare two fields deferred | Accepted; implementation pending (add-yaml-row-filters) |
| [0038](0038-typed-handler-data.md) | Typed handler data: generated `IHandlerData` calls for the targets of `data:` lists, with generated input and new-record classes; the lists stay the run-time permission boundary | Proposed (add-typed-handler-data; amends the ADR-0004 follow-up) |
| [0039](0039-nuget-trusted-publishing.md) | Publish the extension SDK to nuget.org from `release.yml` with trusted publishing (GitHub OIDC, no stored API key) | Proposed (settles the ADR-0029 registry follow-up) |
| [0040](0040-cli-as-dotnet-tool.md) | Ship the `karu` CLI as a framework-dependent .NET tool `Karu.Cli` on nuget.org for developers; servers keep the bundles | Proposed (add-nuget-distribution; amends ADR-0029's "dotnet tool" option) |
| [0041](0041-release-from-a-workflow-run.md) | Start releases from a `workflow_dispatch` run on `main` with a version input; the workflow creates the tag after every smoke test passed | Proposed (add-dispatch-release; amends ADR-0029 Versioning) |
| [0042](0042-storage-mapping-for-existing-databases.md) | Storage mapping for existing databases: managed and mapped entities in `infra/storage/<feature>.yaml`, never altered by Karu, checked at startup | Accepted; implementation pending (add-storage-mapping; amends ADR-0001, 0006, 0021, 0022) |
| [0043](0043-platform-tables-in-a-postgresql-schema.md) | Platform tables in a configurable PostgreSQL schema: `platformSchema` on a data source, names qualified through `PlatformNames`, a startup guard against two platform histories | Accepted; implementation pending (add-platform-schema) |
| [0044](0044-generate-the-model-from-an-existing-database.md) | Generate the model from an existing database: `karu db import` writes complete application and storage files from the schema, checked before writing; PostgreSQL `char(n)` read without padding | Accepted; implementation pending (add-db-import; reverses the Phase 5 `scaffold` exclusion) |
| [0045](0045-record-keys-and-typed-single-ids.md) | Record keys and typed single ids (partial implementation of D28): `id: int \| uuid \| string`, one canonical `RecordKey` on every path, platform `record_key` columns; int64 default and integer ids as JSON numbers kept | Accepted; implementation pending (add-record-keys; amends D28) |
| [0046](0046-composite-record-keys-on-unreferenced-entities.md) | Composite record keys on entities nothing references (extends D28): `key: [field, ...]`, no reference/children/approvals on such an entity, composite `RecordKey` text on reads, writes and platform records | Proposed (add-composite-keys; extends D28 and ADR-0045) |
| [0047](0047-sql-server-provider.md) | SQL Server provider: `Microsoft.Data.SqlClient` with one named licence exception (`Microsoft.Data.SqlClient.SNI.runtime`, terms shipped in the Windows bundles), `Latin1_General_100_BIN2` text columns, a transaction-owned `sp_getapplock` writer gate and `SNAPSHOT` reads | Proposed (add-sqlserver-provider) |
| [0048](0048-mapped-sqlserver-text-and-time.md) | Mapped SQL Server tables: the database's own text comparison (no `COLLATE`), and UTC wall-clock time for declared `datetime`/`datetime2`/`smalldatetime` columns | Proposed (add-sqlserver-existing-databases) |
