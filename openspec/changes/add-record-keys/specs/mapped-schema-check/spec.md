# Spec Delta

## ADDED Requirements

### Requirement: Key column types
The check SHALL compare a mapped key column, and every reference column, with the key type: an int key needs an
integer column, a uuid key a `uuid` column on PostgreSQL or a text column on SQLite, and a string key a text column
(`text`, `varchar(n)` or `char(n)`) whose declared length, if any, is not shorter than `max`. A mismatch is an error;
a longer column is fine.

#### Scenario: Uuid key on a text column on PostgreSQL
- **GIVEN** `id: uuid` mapped on a PostgreSQL column of type `text`
- **WHEN** the check runs
- **THEN** it reports an error saying the uuid key needs a `uuid` column

#### Scenario: String key longer than the column
- **GIVEN** `id: { type: string, assigned: true, max: 20 }` mapped on a `varchar(10)` column
- **WHEN** the check runs
- **THEN** it reports an error saying the column holds at most 10 characters and the key allows 20

#### Scenario: Reference to a string key on an integer column
- **GIVEN** a reference to a string-keyed entity mapped on an `integer` column
- **WHEN** the check runs
- **THEN** it reports an error naming the reference and the key type string

#### Scenario: Fixture with uuid and string keys
- **GIVEN** `samples/legacy-orders` on a database built from either fixture
- **WHEN** `karu db verify` runs
- **THEN** it reports no error for `Shipper` and `Territory`
