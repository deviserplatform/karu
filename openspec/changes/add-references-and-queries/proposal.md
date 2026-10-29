# Proposal: references and queries

## Why

The running platform knows only flat entities: `Product.brand` is free text and `Product.category` an enum, so
the back office cannot model the catalogue the pilot needs (docs/design/pilot-model, build order step 1).
References between entities and named queries are the base every later slice (UI overrides, commands, views,
approvals) builds on, and soft delete (ADR-0022) has to be in the schema before real data exists.

## What Changes

- **Reference fields.** A field may declare `ref: Entity` or `ref: Feature.Entity` instead of `type`
  (ADR-0015). The validator resolves every reference at load with did-you-mean and qualify-it hints. A reference
  is stored as an `<field>_id` column with a foreign key and an index.
- **Writes check references.** Creating a record checks that each referenced id exists and is live; reads return
  a reference as `{ id, display }`. The display text follows a fixed convention: the field `name`, else the
  first string field, else the id. No new keyword.
- **Lookups.** `GET /api/lookup/{feature}/{Entity}?q=` returns live records as `{ id, display }` for pickers.
- **Named queries.** A feature file may declare `queries:` with `from`, `select`, `where` and `orderBy`.
  `select`, `where` and `orderBy` accept reference paths such as `brand.name` (joins). `where` uses the ADR-0002
  condition grammar. Queries are served at `GET /api/query/{feature}/{Query}` with paging, and sorting limited to
  the selected fields. Query `params`, `.sql` queries and user filters are not part of this change.
- **Soft delete, storage and reads only (ADR-0022).** Every entity gets a platform field `deletedAt` (reserved
  name, after `id`). Every compiled query, count, lookup, reference check and uniqueness check sees only live
  rows. Unique fields get partial unique indexes (`WHERE "deleted_at" IS NULL`). No delete endpoint yet; delete
  is a standard command (ADR-0023, a later slice).
- **Default UI.** Reference fields appear as list columns showing the display text (sortable by it) and as
  lookup controls on create forms. Navigation lists Products, Brands and Categories.
- **Sample model.** `samples/backoffice` gains Brand and Category (with `parent: { ref: Category }`); Product's
  `brand` and `category` become references, Product gains `status` (enum), and the queries `AllProducts` and
  `ActiveProducts` are added.
- **BREAKING: the dev database is recreated.** Changing `category` from enum to reference and adding `deletedAt`
  and partial unique indexes to an existing table need alter-column and index migrations, which do not exist
  yet (only new tables are supported). This change does not add them. Instead the sample's migrations are
  regenerated from an empty schema as one new `0001` script, and the snapshot format moves to version 2.
  Developers delete `samples/backoffice/data/backoffice.db` and run `karu migrate`. Startup and `karu migrate`
  refuse a database whose journal lists a script that no longer exists, with a hint to recreate it. Alter-column
  migrations stay a later change (pilot-model README Q9, Q14).

## Capabilities

### New Capabilities

- `entity-references`: declaring, resolving, storing, validating and reading references between entities, the
  display-text convention and the lookup endpoint.
- `named-queries`: declaring queries in YAML, validating them at load, compiling them with reference joins and
  serving them with paging and sort.
- `soft-delete`: the platform `deletedAt` field, live-only reads and uniqueness among live records.

### Modified Capabilities

- `model-loading`: field declarations allow `ref` instead of `type`; `deletedAt` is a reserved field name.
- `metamodel`: the sample's Product fields change; a reference field carries its target entity.
- `data-api`: list items exclude `deletedAt` and show references as `{ id, display }`; sort by a reference sorts
  by its display text; create takes a reference id and rejects unknown or deleted targets.
- `schema-migrations`: snapshot format 2 (references, `deletedAt`, partial unique indexes); tables created in
  reference order; the sample's first script changes; a journalled script missing from the folder is drift.
- `sqlite-dialect`: foreign-key columns, reference indexes, partial unique indexes, joins and the live-row filter
  in compiled queries.
- `ui-metadata`: reference columns and lookup form fields; navigation with three entities.
- `web-renderer`: list cells show reference display text; the create form has a lookup control.

## Design decisions relied on

- ADR-0001 (one YAML file per layer per feature): queries live in `<feature>.app.yaml`; the qualifier is the
  folder name in PascalCase.
- ADR-0002 (structured conditions): the `where` grammar, operator set and null semantics.
- ADR-0003 (SqlKata compiles, Dapper executes, behind the query-compiler interface): joins, the live-row filter
  and LIKE escaping are resolved before the interface.
- ADR-0015 (references by name, `Feature.Element` across features): `ref`, `from` and resolution at load; names
  unique within a feature across entities and queries.
- ADR-0021 (one dialect provider per database): foreign keys, partial unique indexes and joins are emitted by the
  SQLite provider; golden-SQL covers the new query shapes for all three compilers.
- ADR-0022 (soft delete): `deletedAt`, live-only reads and partial unique indexes. Its open point about the
  walking skeleton's table is settled here by recreating the development database.

## Models touched

- **Application model:** yes. New `ref` field form and `queries:` section in `schemas/app.schema.json`; the
  sample catalogue feature.
- **UI model:** no UI files (still rejected). The computed default UI changes (reference columns, lookups).
- **Infrastructure model:** no change (`infra/datasources.yaml` unchanged).

## Impact

- Code: `Karu.Metamodel` (reference field, `deletedAt`, queries), `Karu.Model` (schema, reference and query
  rules), `Karu.Data` (resolver with joins, record service, snapshot v2, migration drift), `Karu.Data.Sqlite`
  (DDL, compiler joins), `Karu.Runtime` (query and lookup endpoints), `Karu.Ui`, `web/` (lookup control, ref
  cells), `samples/backoffice`, `schemas/`.
- API: new `/api/query/...` and `/api/lookup/...`; list items' reference fields change shape (**BREAKING** for
  clients of the walking skeleton, which has only the bundled renderer).
- Dependencies: none added (no NuGet or npm package).
- Data: existing development databases must be deleted and migrated again.
