---
status: accepted
date: 2026-10-29
decision-makers: Karthick
---

# Every delete is a soft delete: a platform `deletedAt` field

## Context and Problem Statement

What does "delete" do to a record? The choice affects every query, every unique field and every migration, and it is expensive to change once real data exists. The pilot (ADR-0020) holds orders, customers and returns that people will want to inspect or restore, and the platform promises traceability through the audit trail and Git.

## Decision Drivers

* Records can be recovered; deletions can be traced (design principle 5)
* One rule in the engine, not a convention every query author must remember
* Unique fields (such as `sku`) must not be blocked forever by a deleted record
* Cheap now, costly to retrofit after real data exists
* Personal data may need real erasure

## Considered Options

* Always soft delete with a platform `deletedAt` field
* Hard delete
* A choice per entity
* A "Deleted" state in each entity's state machine

## Decision Outcome

Chosen option: "Always soft delete with a platform `deletedAt` field".

* The platform adds `deletedAt` (UTC date-time, null while the record is live) to every entity, after `id`. It is never written in YAML, and `deletedAt` is a reserved field name like `id`.
* The delete command sets `deletedAt`. The audit trail records who deleted the record and when (ADR-0018); only the time is stored on the row.
* The engine adds `deletedAt IS NULL` to every compiled query, count, reference lookup and uniqueness check, before the row-level filter (ADR-0018). User filters and views cannot widen it.
* Deleting an aggregate root soft-deletes its children. A record that live records still reference cannot be deleted.
* Unique fields are unique among live records only: a partial unique index (`UNIQUE ... WHERE deletedAt IS NULL`). SQLite, PostgreSQL and SQL Server all support partial or filtered unique indexes, so each dialect provider (ADR-0021) can emit one.
* Developer-written `.sql` queries are not rewritten; they must add the condition themselves.

### Consequences

* Good, because no record is lost by a delete, and a mistaken delete can be undone with SQL
* Good, because one engine rule replaces a convention every query would have to follow
* Good, because deleting is decided before the first real migrations exist
* Bad, because deleted rows stay in the database and in indexes, so tables grow
* Bad, because unique fields need partial unique indexes, which the walking skeleton's migration does not have yet
* Bad, because soft-deleted personal data is still stored; erasure requests need a separate purge or anonymise operation
* Bad, because `.sql` queries can show deleted rows if their author forgets the condition

## Pros and Cons of the Options

### Always soft delete with a platform `deletedAt` field

* Good, because it is uniform and the engine enforces it
* Bad, because of the costs above

### Hard delete

* Good, because simplest, and erasure is trivial
* Bad, because nothing can be restored and referencing records need cascade rules

### A choice per entity

* Good, because each entity gets the behaviour it needs
* Bad, because every query, report and migration must handle both, and the choice is hard to reverse

### A "Deleted" state in each entity's state machine

* Good, because it reuses state machines
* Bad, because it needs a state machine on every entity, and it mixes lifecycle with removal

## More Information

* Source: pilot-model review on 2026-10-29, design plan decision D22, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 2.
* Related: ADR-0006 (migrations), ADR-0018 (audit trail, row-level filter), ADR-0021 (dialect providers emit the partial index), ADR-0023 (delete as a standard command).
* Open points, not decided here:
  * The walking skeleton's `catalogue_product` table has no `deletedAt` and a plain unique index on `sku`. Fixing it needs alter-column and index migrations, which exist only for new tables today. A development database can be recreated until then.
    * Settled for development in change add-references-and-queries: the sample's migrations were regenerated with `deleted_at` and partial unique indexes, and the dev database is recreated. Alter-column and index migrations were still missing then.
    * Amended 2026-11-01: alter-column and index migrations are built (change add-alter-migrations). A field that becomes unique gets the partial unique index `ux_<table>_<column> ... WHERE "deleted_at" IS NULL`, a field that stops being unique has it dropped, and every alter script keeps soft-deleted rows with their `deleted_at`. Dropping and renaming entities stay open (ADR-0006).
  * A restore command (Admin only), or recovery by SQL only.
  * A purge or anonymise operation for personal data (Customer), and keeping erased values out of the audit trail.
  * Pilot-model README question 14 tracks these.
    * Amended 2026-11-11 with change add-conditions-audit-row-filter: the audit trail is built, so "who deleted a record" is answered by its `Deleted` entry. The trail is erasure-ready only in structure (it stores values per field); purge or anonymise of personal data, and blanking erased values in the trail, stay open.
* Amended 2026-11-15 with change add-sql-queries: developer-written sql queries are not rewritten by the platform, so they exclude soft-deleted rows only by conditions the developer writes: `"deleted_at" IS NULL` for every soft-deletable table in the `FROM` and `JOIN` clauses. The sample's `BrandSummary` does it for both tables (`b."deleted_at" IS NULL AND p."deleted_at" IS NULL`) and a test proves a deleted product is not counted on SQLite and PostgreSQL; the runtime README ("Writing sql queries") says so. Open: nothing in the loader checks that the condition is present (a lexical check could warn); a sql query that wants deleted rows (an audit report) simply leaves it out.
* Amended 2026-11-10: the root-to-children cascade is built (change add-children-and-value-objects). Deleting a root soft-deletes it and its live children with one `deleted_at` in one transaction; children removed earlier keep their own stamp; a child's reference to its owner does not count as "referenced", while another live record's reference to a child still refuses the delete (409 `referenced`).
* Amended 2026-12-03 with change add-storage-mapping (proposed, ADR-0042): the platform `deletedAt` stays the rule for managed entities. A mapped entity (an existing table) declares its own strategy in `infra/storage/<feature>.yaml`: a timestamp column (null is live), a flag column (not true is live), or none, in which case deletes are disabled (HTTP 405) or `hard` (SQL `DELETE`). The strategy's live condition replaces `deleted_at IS NULL` in every compiled query, count, lookup, reference check and the pending-approval check. Unique fields of mapped entities are checked by a query among live rows, because Karu creates no index on a mapped table.
