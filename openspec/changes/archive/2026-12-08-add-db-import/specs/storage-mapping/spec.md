# Spec Delta

## ADDED Requirements

### Requirement: Fixed-length text read without padding
On PostgreSQL, a string field of a mapped entity whose physical `type` is `char(n)` or `character(n)` SHALL be read
with trailing spaces removed, in every read path. Values are written unchanged; PostgreSQL pads them. There is no
setting. Managed entities, other physical types and SQLite MUST read values exactly as stored.

#### Scenario: Padded code read on PostgreSQL
- **GIVEN** `Sales.Customer.customerCode` mapped to `{ column: CustomerCode, type: char(8) }` and customer 1 storing `ALFKI` in a `char(8)` column
- **WHEN** a client reads customer 1 on PostgreSQL
- **THEN** `customerCode` is `"ALFKI"`, not `"ALFKI   "`

#### Scenario: Same value on both providers
- **GIVEN** the legacy-orders fixture loaded into SQLite and into PostgreSQL
- **WHEN** a client creates a customer with `customerCode` `BLAUS`, reads it back, and lists customers filtered on `customerCode` equal to `BLAUS`
- **THEN** both providers return `"BLAUS"` and the list holds that customer

#### Scenario: Varying text keeps its spaces
- **GIVEN** a mapped string field on a `varchar(30)` column storing `Berlin  ` with two trailing spaces
- **WHEN** the record is read on PostgreSQL
- **THEN** the value is `"Berlin  "`

#### Scenario: Managed entity unchanged
- **GIVEN** a managed entity of the pilot model on PostgreSQL
- **WHEN** a record whose string value ends in spaces is read
- **THEN** the value keeps its trailing spaces
