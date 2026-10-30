# web-renderer Specification

## Purpose
The Angular web app that turns runtime metadata into navigation, routes and pages, using compiled list and
form templates styled by a Tailwind theme whose colours and fonts are CSS variables.

## Requirements

### Requirement: Routes and navigation from metadata
On start the renderer SHALL load `/api/metadata`, create one route per page that renders the compiled
template named by the page, show navigation from metadata, and open the start route for `/`. A page naming an
unknown template MUST show a visible error on that page only.

#### Scenario: Start page
- **GIVEN** the runtime serving the pilot model
- **WHEN** a user opens `/`
- **THEN** the browser shows the Products list at `/catalogue/product` and the navigation shows `Catalogue` with `Products`

#### Scenario: Metadata cannot be loaded
- **GIVEN** `/api/metadata` returns 500
- **WHEN** a user opens the app
- **THEN** the app shows an error message that the application model could not be loaded, instead of a blank page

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

### Requirement: Field rules in the browser
The form MUST check required, minLength, maxLength, min, max and decimal scale before posting, show each
message next to its field, and MUST NOT post while any field is invalid.

#### Scenario: Required field empty
- **WHEN** the user submits the form with `Sku` empty
- **THEN** a message `Sku is required.` shows under `Sku` and no request is sent

### Requirement: Server errors placed on fields
A 422 response SHALL place each error on the control named by its `field`, show errors with a null `field` at
the top of the form, and clear a field's server error when the user edits that field.

#### Scenario: Duplicate SKU from the server
- **GIVEN** an existing product with SKU `TV-55-OLED`
- **WHEN** the user submits a new product with SKU `TV-55-OLED`
- **THEN** the server's message shows under `Sku`, and editing `Sku` removes it

### Requirement: Responsive layout and theme
The templates SHALL be usable at 390 px and 1280 px wide (cards below the `md` breakpoint, a table from
`md`). Colours, font and radius MUST come from CSS variables of the default theme, and the build MUST scan only
the renderer's own sources for Tailwind classes.

#### Scenario: Phone width
- **GIVEN** a 390 px wide viewport
- **WHEN** the Products list is shown
- **THEN** each product is a card and no horizontal scrolling is needed

### Requirement: Smoke tests per template
Playwright smoke tests SHALL cover the list and form templates at 390 px and 1280 px against the built app
served by the real runtime with a freshly migrated database.

#### Scenario: Smoke suite
- **WHEN** the frontend test command runs
- **THEN** list and form tests pass in both viewport projects
