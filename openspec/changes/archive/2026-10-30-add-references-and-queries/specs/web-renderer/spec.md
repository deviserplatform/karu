# Spec Delta

## MODIFIED Requirements

### Requirement: List template
The list template SHALL show the page's columns with labels, load rows from the data endpoint with server-side
sort and paging, show the total count, and offer the page's create action. Decimals MUST be shown from their
string value, formatted with the field's scale, never through a JavaScript number. A reference cell MUST show the
reference's display text, and an empty cell when it is null.

#### Scenario: Sort by a column
- **GIVEN** products named `Alpha`, `Beta` and `Gamma`
- **WHEN** the user activates the `Name` column header twice
- **THEN** the list is requested with `sort=name&dir=desc` and shows `Gamma` first

#### Scenario: Large price displayed exactly
- **GIVEN** a product priced `1234567890123.45`
- **WHEN** the list is shown
- **THEN** the price cell shows `1,234,567,890,123.45`

#### Scenario: Empty list
- **GIVEN** no products
- **WHEN** the list is shown
- **THEN** it shows an empty-state message and the create action

#### Scenario: Reference cell
- **GIVEN** a product of brand `Lumina`
- **WHEN** the Products list is shown
- **THEN** its Brand cell shows `Lumina`

### Requirement: Form template for create
The form template SHALL render one control per field by type (text, number for int, text with decimal input
mode for decimal, select for enum, checkbox for bool, date input for date, and a lookup for ref), mark required
fields, and post the values to the data endpoint. On 201 it MUST return to the list page. A lookup MUST offer
records from the field's lookup endpoint as the user types, show the chosen display text and post the chosen id.

#### Scenario: Create a product from the form
- **GIVEN** the Products list, brand `Lumina` and category `Televisions`
- **WHEN** the user opens the create action, fills in all fields validly, picks `Lumina` and `Televisions` in the lookups and submits
- **THEN** the app returns to the list, which now contains the new product with Brand `Lumina`

#### Scenario: Lookup search
- **GIVEN** brands `Lumina` and `Sonora`
- **WHEN** the user types `son` in the Brand lookup
- **THEN** the lookup endpoint is requested with `q=son` and only `Sonora` is offered
