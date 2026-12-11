# audit-trail Specification

## Purpose
Records who changed which record, when, through which command and which fields changed, in platform tables written in
the same transaction as the change, laid out so a later purge can erase personal values without a trace in the trail.

## Requirements

### Requirement: Audit tables
The runtime platform migration sequence SHALL add `karu_audit_entry` and `karu_audit_change` on SQLite and PostgreSQL.
An entry holds entity type, record key, action (`Created`, `Updated`, `Deleted`, `Command`), command name, actor kind
(`User`, `System`, `Unidentified`), user, cause entry, model commit and UTC time. A change holds its entry, field name,
old and new value and erasure time.

#### Scenario: Fresh database
- **WHEN** the runtime starts on an empty SQLite or PostgreSQL database with the application migrations applied
- **THEN** `karu_platform_migrations` includes versions 1 and 2, and both audit tables exist with their checks and indexes

#### Scenario: Existing approval tables
- **GIVEN** a database where platform migration 1 was applied by an earlier runtime
- **WHEN** the runtime starts
- **THEN** migration 2 runs before any later platform migration, and the approval tables and rows are unchanged

#### Scenario: Audit of a string-keyed record
- **GIVEN** territory `EU/WEST`
- **WHEN** a client updates it
- **THEN** one audit entry holds record key `EU/WEST` with its changed fields

### Requirement: One entry per written record
Every successful write SHALL append one entry for each record it writes: create, update, delete, custom commands and
explicit kind commands, including one that changes nothing. Aggregate children written or soft-deleted with their root,
and records written by subscribers, get their own entries whose cause is the entry of the write that caused them.

#### Scenario: Create a product
- **WHEN** manager.dev creates product 12
- **THEN** one entry exists for `Catalogue.Product` 12 with action `Created`, no command, actor kind `User` and manager.dev's user id, and a change row for each field with a value

#### Scenario: Command
- **GIVEN** Active product 7
- **WHEN** manager.dev runs `DiscontinueProduct` on it
- **THEN** one entry has action `Command`, command `Catalogue.DiscontinueProduct`, and one change `status` from `"Active"` to `"Discontinued"`

#### Scenario: Subscriber write
- **WHEN** manager.dev runs `RepriceProduct` on product 7 and `RecordPriceChange` creates PriceChange 3
- **THEN** the PriceChange entry has action `Created` and its cause is the `RepriceProduct` entry of product 7

#### Scenario: Children and cascade
- **GIVEN** customer 4 with two live addresses
- **WHEN** an Admin deletes customer 4
- **THEN** one `Deleted` entry exists for the customer and one `Deleted` entry for each address, each caused by the customer's entry

### Requirement: Changed fields
A change row SHALL exist for each stored field whose value differs from the stored one, value-object parts by part
(`billing.city`), with old and new value in the API's JSON form (null for empty). `id`, `deletedAt` and owner fields
are never recorded. A create records fields with a value; a delete records none.

#### Scenario: Update changes two fields
- **GIVEN** Draft product 8 with name `Lamp` and price `"500.00"`
- **WHEN** a PUT changes the name to `Desk lamp` and the price to `"450.00"` and sends every other field unchanged
- **THEN** the entry has exactly two changes: `name` `"Lamp"` → `"Desk lamp"` and `price` `"500.00"` → `"450.00"`

### Requirement: Actors
An entry's actor SHALL be `User` with the user id when the caller is a signed-in persisted user, `System` with the
initiating user (if any) for platform-run completions, `System` without a user for commands run by a scheduled job
and their subscribers' writes, and `Unidentified` without a user otherwise. Writing an entry MUST NOT create a user
row.

#### Scenario: Approval completion
- **WHEN** a Manager approves ProductApproval and `PublishProduct` runs
- **THEN** its entry has actor kind `System`, the deciding Manager's user id and command `Catalogue.PublishProduct`

#### Scenario: No signed-in user
- **GIVEN** a model without roles, so access checks are off
- **WHEN** an anonymous caller creates a record
- **THEN** its entry has actor kind `Unidentified`, no user, and no `karu_user` row is created

#### Scenario: Job command
- **GIVEN** the sample job `RefreshPremiumFlags`
- **WHEN** it runs `Catalogue.RefreshPremium` on product 7
- **THEN** the entry has action `Command`, command `Catalogue.RefreshPremium`, actor kind `System` and no user

### Requirement: Audit in the write's transaction
Entries and changes SHALL be written in the transaction of the write, before its events fire. A refused, invalid or
failed write MUST leave no entry, and a failing audit insert MUST roll the whole write back.

#### Scenario: Refused update
- **GIVEN** Active product 7
- **WHEN** a PUT changes its price and is refused with 409
- **THEN** no new entry exists for product 7

#### Scenario: Subscriber failure
- **WHEN** a command's subscriber refuses and the command answers 422 `subscriber`
- **THEN** neither the command's entry nor any subscriber entry exists

### Requirement: Erasure-ready layout
Record values SHALL appear only in the old and new values of change rows; entries hold ids, names of entity types,
commands and fields, kinds and times. Blanking the values of one record's changes (setting them null with an erasure
time) MUST leave none of that record's values anywhere in the audit tables.

#### Scenario: Blank a customer's values
- **GIVEN** customer 4 created and updated with email `ana@example.com`
- **WHEN** a test blanks the old and new values of every change of customer 4's entries and sets their erasure time
- **THEN** no text column of `karu_audit_entry` or `karu_audit_change` contains `ana@example.com`, and the entries and field names remain

### Requirement: Audit on every provider
Entries and changes SHALL have the same meaning on SQLite and PostgreSQL: 64-bit ids, millisecond UTC times and the
same value texts.

#### Scenario: Same trail
- **WHEN** the create, update, command and cascade scenarios run on SQLite and on PostgreSQL
- **THEN** the entries and changes read back are equal apart from ids and times
