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
Playwright smoke tests SHALL cover the list, form and detail templates and the filter bar at 390 px and 1280 px
against the built app served by the real runtime with a freshly migrated database.

#### Scenario: Smoke suite
- **WHEN** the frontend test command runs
- **THEN** list, form, detail and filter tests pass in both viewport projects

#### Scenario: Edit a product end to end
- **GIVEN** the runtime serving the pilot model with one product
- **WHEN** the user opens it from the Products list, changes its price and saves
- **THEN** the detail page shows the new price after a reload, and the list shows it too

### Requirement: Detail template
The detail template SHALL load the record named by the route's `:id` from the page's data endpoint and show it in the
page's sections, with the form template's controls and browser rules. Saving MUST send a PUT of every field and,
on 200, show the stored values and a saved message. On 404 it MUST show that the record was not found.

#### Scenario: Open and save
- **GIVEN** product 7 with price `1299.00` and brand `Lumina` (id 3)
- **WHEN** the user opens `/catalogue/product/7`, changes the price to `1199.00` and saves
- **THEN** a PUT to `/api/data/catalogue/Product/7` carries `price` `"1199.00"` and `brand` 3, and the page shows a saved message

#### Scenario: Server error on save
- **GIVEN** another product with SKU `TV-65-OLED`
- **WHEN** the user changes product 7's SKU to `TV-65-OLED` and saves
- **THEN** the server's message shows under `Sku`, and editing `Sku` removes it

#### Scenario: Record not found
- **WHEN** the user opens `/catalogue/product/999` and the server answers 404
- **THEN** the page shows that the product was not found and a link back to the Products list

#### Scenario: Create route is not a record id
- **WHEN** the user opens `/catalogue/product/new`
- **THEN** the create form is shown, not the detail page

### Requirement: Sections on forms
The form and detail templates SHALL render one block per section in order, with the section title as a heading when
it has one, and the section's fields in order inside it.

#### Scenario: Product sections
- **GIVEN** `ProductDetail` with sections `Identity`, `Pricing and warranty` and an untitled section holding `status`
- **WHEN** a product is opened
- **THEN** the headings `Identity` and `Pricing and warranty` appear in that order, and `Status` follows in a block without a heading

### Requirement: Rows open the detail page
When a list page names a `detailPage`, activating a row on the table or a card on a phone SHALL open that page's
route with the row's `id`. Rows MUST be reachable by keyboard.

#### Scenario: Open a product from the list
- **GIVEN** the Products list showing product 7
- **WHEN** the user activates its row
- **THEN** the browser shows `/catalogue/product/7`

### Requirement: Columns by path
The list template SHALL read each cell by the column's `field` as a whole key, so a path column such as `brand.name`
shows the row's `"brand.name"` value, formatted by the column's type, and an empty cell when it is null.

#### Scenario: Brand name column
- **GIVEN** a query row with `"brand.name": "Lumina"`
- **WHEN** the Products list is shown
- **THEN** its Brand name cell shows `Lumina`

### Requirement: Filter bar
A list page with `filters` SHALL show a filter bar offering only those fields, the field's `ops`, and a value control
by type (lookup for a reference). Each added filter SHALL appear as a removable chip and be sent as an `f` parameter.
Adding or removing a filter MUST return to page 1. A 400 MUST show its messages above the list.

#### Scenario: Filter by status
- **GIVEN** the Products list
- **WHEN** the user picks `Status`, `eq` and `Active` and adds the filter
- **THEN** the list is requested with `f=status:eq:Active&page=1` and a chip `Status eq Active` appears

#### Scenario: Remove a filter
- **GIVEN** a chip `Status eq Active`
- **WHEN** the user removes it
- **THEN** the list is requested without `f`

#### Scenario: Filter by brand through a lookup
- **WHEN** the user picks `Brand`, types `lum` and chooses `Lumina` with id 3
- **THEN** the list is requested with `f=brand:eq:3` and the chip shows `Brand eq Lumina`
