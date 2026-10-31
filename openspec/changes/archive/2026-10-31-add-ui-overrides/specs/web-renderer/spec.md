## MODIFIED Requirements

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

## ADDED Requirements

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
