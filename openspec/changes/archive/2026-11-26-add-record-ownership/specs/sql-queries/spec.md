# Spec Delta: sql-queries

## MODIFIED Requirements

### Requirement: Unfiltered declared
A sql query that reads an entity with a `rowFilter` or an `ownership` MUST declare `unfiltered: true`; without it
loading MUST fail at the `reads` item (KARU822). `unfiltered: true` on a query that reads no such entity MUST be KARU822
too. Developer SQL is never row-filtered or ownership-filtered.

#### Scenario: Filtered entity without unfiltered
- **GIVEN** `reads: [Product, Brand]`, Product's `rowFilter: ProductsForRole` and no `unfiltered`
- **WHEN** the model is loaded
- **THEN** KARU822 at `Product` says the SQL is not filtered by `ProductsForRole` and the query must say `unfiltered: true`

#### Scenario: Owned entity without unfiltered
- **GIVEN** `reads: [Customer]`, Customer's `ownership: { field: owner }` and no `unfiltered`
- **WHEN** the model is loaded
- **THEN** KARU822 at `Customer` says the SQL is not filtered by the ownership of `Customers.Customer` and the query must say `unfiltered: true`

#### Scenario: Unneeded unfiltered
- **GIVEN** `reads: [Brand]`, Brand has no row filter and no ownership, and `unfiltered: true`
- **WHEN** the model is loaded
- **THEN** KARU822 at `unfiltered` says no entity in reads has a row filter or an ownership

#### Scenario: Rows the filter would hide
- **GIVEN** a code-built model whose row filter hides Draft products from every role, one Draft product, and a sql query with `reads: [Product]`, `unfiltered: true` and permission `[Analyst]`
- **WHEN** the query is run for a caller with role Analyst
- **THEN** the Draft product is in the result, while the entity list read for the same caller omits it
