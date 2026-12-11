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
The templates SHALL be usable at 390 px and 1280 px wide (cards below `md`, tables from `md`). Colours, font and radius MUST come from semantic CSS variables with light and dark defaults and optional model-theme overrides. Tailwind SHALL scan only renderer sources, preserving `source(none)` and `@source "./app"`.

#### Scenario: Phone width
- **GIVEN** a 390 px wide viewport
- **WHEN** the Products list is shown
- **THEN** each product is a card and no horizontal scrolling is needed

### Requirement: Smoke tests per template
Playwright smoke tests SHALL cover the list, form and detail templates, the filter bar, sign-in, record actions,
views, My approvals, the record Approvals list, the decision dialog, value-object fields and child grids at 390 px and
1280 px against the built app served by the real runtime with a freshly migrated database.

#### Scenario: Smoke suite
- **WHEN** the frontend test command runs
- **THEN** list, form, detail, filter, sign-in, action, view, My approvals, record Approvals list, decision dialog, value-object and child-grid tests pass in both viewport projects

#### Scenario: Edit a product end to end
- **GIVEN** the runtime serving the pilot model with one product, and the user signed in as `manager.dev`
- **WHEN** the user opens it from the Products list, changes its price and saves
- **THEN** the detail page shows the new price after a reload, and the list shows it too

#### Scenario: Product lifecycle end to end
- **GIVEN** the runtime serving the pilot model with a Draft product, and the user signed in as `manager.dev`
- **WHEN** the user approves the product's approval in its Approvals list, then activates `Discontinue product` and confirms
- **THEN** the progress shows Active and then Discontinued, and after the second step the fields are read-only

#### Scenario: Views end to end
- **GIVEN** the runtime serving the pilot model with a Draft and an Active product, and the user signed in as `manager.dev`
- **WHEN** the user opens `Draft products` in the navigation, then approves the Draft product's approval
- **THEN** the list first shows the test's Draft product, and after the reload it no longer shows it, while `Active products` shows both

#### Scenario: Customer with addresses end to end
- **GIVEN** the runtime serving the sample, and the user signed in as `manager.dev`
- **WHEN** the user creates a customer with a billing address and two addresses, reopens it, removes one address, adds another and saves
- **THEN** after a reload the billing address and exactly the two remaining addresses are shown

#### Scenario: Blocked customer end to end
- **GIVEN** a customer with one address, open in its detail page as `manager.dev`
- **WHEN** the user runs `Block customer` with a reason
- **THEN** the address grid becomes read-only with no add or remove buttons, while the customer's own fields can still be saved

### Requirement: Detail template
The detail template SHALL load the record named by the route's `:id` from the page's data endpoint and show it in the
page's sections, with the form template's controls and browser rules. Saving MUST send a PUT of every field except
read-only fields and, on 200, show the stored values and a saved message. On 404 it MUST show that the record was not
found. When the record's `_actions` lacks `update`, the fields MUST be read-only and no save button shown.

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

#### Scenario: Read-only state field not sent
- **GIVEN** `ProductDetail` whose `status` field has `readOnly: true`, and product 7 in state Active
- **WHEN** the user changes the price and saves
- **THEN** `Status` shows `Active` and cannot be edited, and the PUT body has no `status`

#### Scenario: Record that cannot be edited
- **GIVEN** product 8 whose `_actions` is `["delete"]`
- **WHEN** the user opens `/catalogue/product/8`
- **THEN** every field is read-only and there is no save button

#### Scenario: Records without actions
- **GIVEN** a runtime whose records carry no `_actions`
- **WHEN** the user opens a product
- **THEN** the fields can be edited and saved as before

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

### Requirement: Sign-in and user switch
When `GET /api/session` reports access checks on and no user, the renderer SHALL show a sign-in page: with the dev identity it lists dev users with roles and picking one signs in; with the provider it shows one Sign in button. The activity bar user menu SHALL show the signed-in user with Sign out, and Switch user only with dev identity. A 404 from `/api/session` MUST count as access checks off.

#### Scenario: Sign in as a dev user
- **GIVEN** a runtime with access checks on, `"identity":"dev"` and no session
- **WHEN** the user opens `/` and picks `manager.dev`
- **THEN** `POST /api/session` is sent with `{ "user": "manager.dev" }`, the start page is shown, and the activity bar user menu shows `manager.dev`

#### Scenario: Switch user
- **GIVEN** the user signed in as `manager.dev`
- **WHEN** the user switches to `warehouse.dev`
- **THEN** the app reloads its metadata, and the navigation no longer shows `Brands`

#### Scenario: Runtime without sessions
- **GIVEN** `/api/session` answers 404
- **WHEN** the user opens `/`
- **THEN** the start page is shown with no sign-in page and no user in the activity bar user menu

### Requirement: Record action buttons
The list template SHALL show, per row and card, a button for each action in the row's `_actions` that the page's
`recordActions` holds and does not mark `hidden`, other than `update`. The detail template SHALL show them as header
buttons. Buttons SHALL use the action's label and be styled by `intent`, neutral when it has none.

#### Scenario: Row button by state
- **GIVEN** a Products list with a Draft row whose `_actions` is `["update", "PublishProduct"]` and an Active row whose `_actions` is `["update", "DiscontinueProduct"]`
- **WHEN** the list is shown
- **THEN** the Draft row has a `Publish product` button and no `Discontinue product` button, and the Active row the opposite

#### Scenario: Hidden hint
- **GIVEN** a record action with `hidden: true` listed in a row's `_actions`
- **WHEN** the list is shown
- **THEN** no button for it appears

#### Scenario: Run a command from the detail page
- **GIVEN** product 7 in state Draft, open on its detail page
- **WHEN** the user activates `Publish product`
- **THEN** `POST /api/command/catalogue/PublishProduct/7` is sent, and the page shows the returned record with status `Active` and its new buttons

### Requirement: Confirm and input dialogs
An action with `confirm: true`, and every delete, SHALL ask for confirmation before its request. An action with `input`
SHALL open a dialog built from its input fields with the form rules, send the values as the body, and show 422 errors
in the dialog. Cancelling MUST send nothing.

#### Scenario: Confirm a discontinue
- **WHEN** the user activates `Discontinue product` and cancels the confirmation
- **THEN** no request is sent

#### Scenario: Input dialog
- **GIVEN** a record action `CancelOrder` with a required input `reason`
- **WHEN** the user activates it, submits with `reason` empty, then types `Customer called` and submits
- **THEN** the first submit shows `Reason is required.` and sends nothing, and the second sends `{ "reason": "Customer called" }`

#### Scenario: Delete from the list
- **GIVEN** a Brands list row whose `_actions` contains `delete`
- **WHEN** the user activates `Delete` and confirms
- **THEN** `DELETE /api/data/catalogue/Brand/<id>` is sent and the list is loaded again

### Requirement: Action errors shown
A 403 or 409 answer to an action SHALL show its messages above the list or at the top of the detail page, and the
renderer MUST reload the affected rows or record afterwards.

#### Scenario: Referenced brand
- **GIVEN** a brand that products use
- **WHEN** the user deletes it and the server answers 409 `referenced`
- **THEN** the message naming Products is shown above the Brands list, and the brand is still listed

### Requirement: State progress
A detail page with `stateField` SHALL show the field's values in order as a progress bar, with the record's current
value marked as current, and refresh it after every command.

#### Scenario: Active product
- **GIVEN** `ProductDetail` with `stateField` `status` (Draft, Active, Discontinued) and product 7 in state Active
- **WHEN** product 7 is opened
- **THEN** the progress shows Draft, Active and Discontinued in that order with Active marked as current

### Requirement: Views from navigation
A navigation item with a `view` SHALL link to its page's route with `?view=<View>`, and the list template SHALL send
that view as the `view` parameter of every list request. The item SHALL be marked current only while that view is
shown, and the item without a view only while no view is shown. A start route with `?view=` MUST open with the view.

#### Scenario: Open a view from the navigation
- **GIVEN** navigation items `Products` and `Draft products` (page `ProductList`, view `DraftProducts`)
- **WHEN** the user activates `Draft products`
- **THEN** the browser shows `/catalogue/product?view=DraftProducts`, the list is requested with `view=DraftProducts&page=1`, and `Draft products` is marked current while `Products` is not

#### Scenario: Start route with a view
- **GIVEN** metadata whose start route is `catalogue/product?view=DraftProducts`
- **WHEN** the user opens `/`
- **THEN** the browser shows `/catalogue/product?view=DraftProducts` and the list is requested with `view=DraftProducts`

#### Scenario: Runtime without views
- **GIVEN** metadata with no `views` and no navigation `view`
- **WHEN** the user opens the Products list
- **THEN** no view picker is shown and the list is requested without `view`, as before

### Requirement: View picker on list pages
A list page with `views` SHALL show a view picker: `All` first, then each view by label, with the shown one marked
current. Picking a view SHALL navigate to `?view=<View>`, and `All` SHALL remove it. A 400 answer for an unknown view
MUST show its message above the list.

#### Scenario: Pick a view on the list
- **GIVEN** the Products list without a view
- **WHEN** the user picks `Active products` in the view picker
- **THEN** the browser shows `/catalogue/product?view=ActiveProducts` and `Active products` is marked current in the picker

#### Scenario: Back to all
- **GIVEN** the Products list with the view `ActiveProducts`
- **WHEN** the user picks `All`
- **THEN** the browser shows `/catalogue/product` and the list is requested without `view`

#### Scenario: Unknown view in the address
- **WHEN** the user opens `/catalogue/product?view=Bogus` and the server answers 400 `unknownView`
- **THEN** its message is shown above the list and no view is marked current

### Requirement: Views and user filters combine
While a view is shown, the user's filters SHALL be sent as `f` parameters together with `view`, so both apply.
Switching to another view or to `All` MUST clear the user's filters and return to page 1. The empty state MUST say that
no records match when a view or a filter is applied.

#### Scenario: Filter inside a view
- **GIVEN** the Products list with the view `DraftProducts`
- **WHEN** the user adds the filter `Sku startsWith tv`
- **THEN** the list is requested with `view=DraftProducts`, `f=sku:startsWith:tv` and `page=1`

#### Scenario: Switching the view clears filters
- **GIVEN** the Products list with the view `DraftProducts` and the chip `Sku startsWith tv`
- **WHEN** the user picks `Active products`
- **THEN** the chip is gone and the list is requested with `view=ActiveProducts&page=1` and no `f`

#### Scenario: Empty view
- **GIVEN** the view `DiscontinuedProducts` and no discontinued products
- **WHEN** the list is shown
- **THEN** it shows that no records match, not the message about creating the first record

### Requirement: My approvals page
The `approvals` template SHALL load the page's data endpoint with `page` and `size=25`, show the total, and list each item with its record's display text, approval label and step label from the page's `approvals` definitions, and requested time. Rows SHALL be cards below `md` and a table from `md`, with paging. With no items it SHALL show an empty state.

#### Scenario: Pending items
- **GIVEN** metadata with `karu.MyApprovals` and a pending item for Product 7 with display `55" OLED TV` and step `ManagerReview`
- **WHEN** the user opens `/approvals`
- **THEN** the page `My approvals` shows a row with `55" OLED TV`, `Product approval` and `Manager review`, and the total 1

#### Scenario: Nothing waiting
- **GIVEN** the pending endpoint answers `items: []`
- **WHEN** the user opens `/approvals`
- **THEN** the page says that no approvals are waiting

#### Scenario: Next page
- **GIVEN** 30 pending items
- **WHEN** the user goes to the next page
- **THEN** the pending endpoint is requested with `page=2&size=25`

### Requirement: Record links on My approvals
A row SHALL link to the route of its definition's `detailPage` with the record's key, taken from `recordKey` (or
`recordId` when an older runtime sends no `recordKey`) and escaped with `encodeURIComponent`. When metadata names no definition or no detail page for the item, the row SHALL show the display text without a link and the raw approval and step names.

#### Scenario: Open the record
- **GIVEN** the row for Product 7
- **WHEN** the user activates its record link
- **THEN** the browser shows `/catalogue/product/7`

#### Scenario: Unknown definition
- **GIVEN** a pending item whose definition `Catalogue.OldReview` is not in metadata
- **WHEN** My approvals is shown
- **THEN** the row shows its display text with no link and the names `Catalogue.OldReview` and its step name

#### Scenario: String record key
- **GIVEN** a pending item with `recordKey` `"EU/WEST,2"`
- **WHEN** the user activates its record link
- **THEN** the browser shows the territory detail route, whose last path segment decodes to `EU/WEST,2`

### Requirement: Approvals list on the record
A detail page with `approvals` SHALL load `<dataEndpoint>/<id>` and show each request, newest first, with its approval label and status, and per step its label and status and its assignments' approver, status, comment and decision time, using the block's labels. With no requests it SHALL say so. A detail page without `approvals` MUST NOT request it.

#### Scenario: Rejected then pending
- **GIVEN** Product 7 with a Pending request and an older Rejected request whose assignment has comment `Not ready`
- **WHEN** the user opens `/catalogue/product/7`
- **THEN** the Approvals list shows the Pending request first, and the Rejected request shows the approver, status `Rejected` and comment `Not ready`

#### Scenario: No approvals metadata
- **GIVEN** metadata whose `ProductDetail` has no `approvals`
- **WHEN** the user opens a product
- **THEN** no record approvals request is sent and no Approvals list is shown

### Requirement: Decision buttons
The record Approvals list SHALL show the block's decisions as buttons only on assignments with `canDecide: true`, and My approvals on every row. Buttons SHALL use the decision labels and be styled by intent with theme tokens.

#### Scenario: Only own assignment
- **GIVEN** a Pending step with assignments for manager.dev (`canDecide: true`) and admin.dev (`canDecide: false`)
- **WHEN** manager.dev opens the record
- **THEN** `Approve` and `Reject` appear only on manager.dev's assignment

### Requirement: Decision dialog
Activating a decision SHALL open a dialog titled with the decision label and holding the comment input with the form rules. Submitting SHALL post `{decision, comment}` to `/api/approvals/<assignmentId>/decision`; cancelling or Escape MUST send nothing. The dialog SHALL be usable by keyboard at 390 px and 1280 px.

#### Scenario: Approve with a comment
- **GIVEN** My approvals with the row for assignment 12
- **WHEN** the user activates `Approve`, types `Looks good` and submits
- **THEN** `POST /api/approvals/12/decision` carries `{ "decision": "Approved", "comment": "Looks good" }`

#### Scenario: Reject without a comment
- **WHEN** the user activates `Reject` on assignment 12 and submits with the comment empty
- **THEN** the body is `{ "decision": "Rejected", "comment": "" }`

#### Scenario: Comment too long
- **WHEN** the user types 2001 characters as the comment and submits
- **THEN** the dialog shows the max-length message under the comment and sends nothing

#### Scenario: Cancel
- **WHEN** the user opens the `Approve` dialog and cancels it
- **THEN** no request is sent

### Requirement: Lists follow a decision
After a 200 decision the dialog SHALL close; My approvals SHALL reload its current page, and the detail page SHALL reload the record, its progress, buttons and Approvals list. A 4xx or 5xx SHALL show its messages in the dialog, a `comment` error under the comment, and after the dialog closes the lists SHALL reload.

#### Scenario: Approved row leaves My approvals
- **GIVEN** My approvals with one row
- **WHEN** the user approves it and the server answers 200
- **THEN** the list is requested again and shows that nothing is waiting

#### Scenario: Record follows the approval
- **GIVEN** Draft Product 7 open with a decidable assignment
- **WHEN** the user approves it and the server answers 200
- **THEN** the record is loaded again, the progress shows Active, and the Approvals list shows the assignment as Approved

#### Scenario: Already decided
- **WHEN** the user approves and the server answers 409 `approvalNotPending`
- **THEN** the dialog shows `This approval is no longer pending.`, and closing it reloads the list

### Requirement: Value fields in forms
Form and detail templates SHALL render a field of type `value` as a labelled group of controls, one per part, with the
part rules, and send it as a nested object, or `null` when it is optional and every part is empty. A server error at
`<field>.<part>` SHALL show under that part's control.

#### Scenario: Create with a billing address
- **GIVEN** `CustomerCreate` with the required value field `billing`
- **WHEN** the user fills its parts and submits
- **THEN** the POST body carries `billing` as an object with line1, line2, city, postalCode and country

#### Scenario: Part rule in the browser
- **WHEN** the user leaves `City` of `Billing` empty and submits
- **THEN** a message `City is required.` shows under it and no request is sent

#### Scenario: Server error on a part
- **WHEN** the server answers 422 with `{ "field": "billing.country", ... }`
- **THEN** its message shows under `Country` of `Billing`, and editing that control removes it

### Requirement: Child grids
A page with `children` SHALL show one grid per collection after the sections, titled with its label: a table from `md`, cards below it, with one editable row per child, `Add` and `Remove` buttons, and the child fields' rules. Saving SHALL send each collection with the root: kept children with `id`, new ones without.

#### Scenario: Edit addresses on the detail page
- **GIVEN** customer 4 with addresses 10 `Home` and 11 `Office`
- **WHEN** the user renames `Home`, removes `Office`, adds `Depot` and saves
- **THEN** the PUT carries `addresses` with `{ "id": 10, "label": ... }` and an item for `Depot` without `id`, and no item with id 11

#### Scenario: Children on the create page
- **WHEN** the user creates a customer and adds two address rows
- **THEN** the POST carries `addresses` with two items without `id`

#### Scenario: Row rule in the browser
- **WHEN** the user adds an address row with no label and submits
- **THEN** `Label is required.` shows in that row and no request is sent

#### Scenario: Server error in a row
- **WHEN** the server answers 422 with `{ "field": "addresses[1].address.city", ... }`
- **THEN** its message shows in the second row under `City`

### Requirement: Read-only child grids
A child grid SHALL be read-only, with no `Add` or `Remove` buttons and disabled controls, when the record lists the collection in `_readOnly` or the record cannot be edited. A read-only collection MUST be sent unchanged or not at all. A 409 at a collection SHALL show its message above the grid.

#### Scenario: Blocked customer's addresses
- **GIVEN** customer 4 with `_readOnly: ["addresses"]` and `_actions` containing `update`
- **WHEN** the user opens it
- **THEN** the customer's fields are editable, the address grid is read-only, and saving sends no change to `addresses`

#### Scenario: Runtime without child metadata
- **GIVEN** metadata whose pages carry no `children`
- **WHEN** the user opens a product
- **THEN** no child grid is shown and the PUT body has no collection keys, as before

### Requirement: requiredWhen in the browser
On create and detail forms the renderer SHALL evaluate a field's `requiredWhen` on the current form values (state and
read-only fields from the record or their default) whenever a value changes. While it holds, the field MUST show as
required and the form MUST NOT post while it is empty, showing `<Label> is required.` under it.

#### Scenario: Business customer
- **GIVEN** the `CustomerCreate` form
- **WHEN** the user picks segment `Business`, leaves `Tax number` empty and saves
- **THEN** `Tax number is required.` shows under `Tax number` and no request is sent

#### Scenario: Back to Consumer
- **GIVEN** the message above
- **WHEN** the user picks segment `Consumer` and saves
- **THEN** the message is gone, the field is no longer marked required, and the POST is sent

### Requirement: Read-only fields on the detail page
Fields named in the record's `_readOnly` SHALL be shown with disabled controls and MUST be left out of the PUT body;
the other fields stay editable.

#### Scenario: Active product price
- **GIVEN** product 7 whose record has `_readOnly: ["price"]` and `_actions` containing `update`
- **WHEN** the user opens `/catalogue/product/7`, changes the name and saves
- **THEN** the price control is disabled and the PUT body has `name` but no `price`

### Requirement: Browser condition semantics
The browser's condition evaluation SHALL give the expected result for every case of the shared condition case file,
the same file the server and SQL tests use.

#### Scenario: Shared cases in the browser
- **WHEN** the renderer's condition tests run
- **THEN** every case of the shared file passes

### Requirement: Field condition smoke tests
Smoke tests against the real runtime and the sample SHALL cover `requiredWhen` and a read-only field.

#### Scenario: Tax number on the real runtime
- **GIVEN** the runtime serving the sample, with `manager.dev` signed in
- **WHEN** the user creates a Business customer with a test-unique number and no tax number, then fills it in
- **THEN** the form first shows `Tax number is required.` and then saves the customer

#### Scenario: Price of an active product on the real runtime
- **GIVEN** an Active product created and approved by the test
- **WHEN** `manager.dev` opens its detail page
- **THEN** the price control is disabled and saving a new name succeeds

### Requirement: Notification bell
When metadata has `notifications` and a user is signed in, the activity bar's bottom controls SHALL show a bell before the theme picker and user menu, with unread count (hidden at 0, `99+` above 99) linking to its page route. Count SHALL load at start, after navigation, on window focus, every 30 s while visible and after marking. A 401 hides the bell; without the block there is no bell or request.

#### Scenario: Unread count
- **GIVEN** metadata with `notifications` and the unread endpoint answering `{ "count": 3 }`
- **WHEN** the signed-in user opens the start page
- **THEN** the activity bar shows the bell with `3`, and activating it shows `/notifications`

#### Scenario: Count refreshed
- **GIVEN** the bell shows `3` and the endpoint now answers `{ "count": 4 }`
- **WHEN** the user navigates to another page
- **THEN** the bell shows `4` without reloading the app

#### Scenario: No notifications block
- **GIVEN** metadata without `notifications`
- **WHEN** the app starts
- **THEN** there is no bell and the unread endpoint is never requested

### Requirement: My notifications page
The `notifications` template SHALL load the page's data endpoint with `page` and `size=25` and list each item newest
first with its message text, its time (Intl, the user's language) and an unread marker, as cards below `md` and a
table from `md`, with paging. With no items it SHALL show an empty state.

#### Scenario: Items
- **GIVEN** two items, the newer unread with text `Product NT-1 (Lamp) awaits your approval`
- **WHEN** the user opens `/notifications`
- **THEN** the page `My notifications` shows that text first with an unread marker, and the older item after it

#### Scenario: Nothing yet
- **GIVEN** the endpoint answers `items: []`
- **WHEN** the user opens `/notifications`
- **THEN** the page says there are no notifications

#### Scenario: Next page
- **GIVEN** 30 notifications
- **WHEN** the user goes to the next page
- **THEN** the endpoint is requested with `page=2&size=25`

### Requirement: Message text is shown as text
The renderer SHALL show a notification's text as plain text, never as HTML, so markup in record values cannot run or
change the page.

#### Scenario: Markup in a record value
- **GIVEN** an item with text `Product <img src=x onerror=alert(1)> awaits your approval`
- **WHEN** My notifications is shown
- **THEN** the row shows those characters literally and the page holds no `img` element from it

### Requirement: Record link and mark as read
A row with a `detailPage` SHALL link to that page's route with the record id; opening it SHALL also mark the item read.
An unread row SHALL offer `Mark as read`, and the page `Mark all as read`; each posts its endpoint, updates the rows and
the bell, and on failure shows the error and keeps the row unread.

#### Scenario: Open the record
- **GIVEN** an unread item linked to Catalogue.Product 7 with `detailPage: ProductDetail`
- **WHEN** the user activates its link
- **THEN** `/api/notifications/<id>/read` is posted and the browser shows `/catalogue/product/7`

#### Scenario: Mark one
- **GIVEN** an unread item and the bell showing `1`
- **WHEN** the user activates `Mark as read`
- **THEN** the row loses its unread marker and the bell's count is hidden (the bell itself stays; decided during apply)

#### Scenario: No detail page
- **GIVEN** an item with `detailPage: null`
- **WHEN** My notifications is shown
- **THEN** the row shows its text without a link

### Requirement: Notifications on the real runtime
The smoke suite SHALL show the bell and My notifications against the real runtime and the sample, with assertions
narrowed to the records the test creates, since both viewport projects share one database.

#### Scenario: Notification on the real runtime
- **GIVEN** the sample runtime and manager.dev signed in
- **WHEN** manager.dev creates a product with a test-unique SKU and opens the bell
- **THEN** My notifications shows a row whose text holds that SKU, and opening it shows the product's detail page and marks the row read

### Requirement: Provider sign-in page
With `"identity":"oidc"` and no user the sign-in page SHALL show the text `Sign in with your organisation account.` and
one button that opens `/auth/sign-in?returnUrl=<the current path and query, encoded>` in the same tab, and no dev user
list. When the page URL has `signInError=1` it SHALL also show `Sign-in failed. Try again.`

#### Scenario: Sign in button
- **GIVEN** a mocked session `{ "accessChecks": true, "identity": "oidc", "user": null, "devUsers": [] }`
- **WHEN** the user opens `/catalogue/product?view=DraftProducts` and presses Sign in
- **THEN** the browser navigates to `/auth/sign-in?returnUrl=%2Fcatalogue%2Fproduct%3Fview%3DDraftProducts`, and no `POST /api/session` is sent

#### Scenario: Failed sign-in shown
- **GIVEN** the same mocked session
- **WHEN** the user opens `/?signInError=1`
- **THEN** the sign-in page shows `Sign-in failed. Try again.` and the Sign in button

### Requirement: Provider header
With `"identity":"oidc"` and a signed-in user the activity bar user menu SHALL show the user's name and roles and a Sign out control, and no Switch user section. Sign out SHALL send `DELETE /api/session` and then open the start page, which shows the sign-in page. The status bar SHALL also show the user's roles.

#### Scenario: Sign out
- **GIVEN** a mocked provider session for `Maria Manager` with roles Manager and Sales
- **WHEN** the user opens the user menu and presses Sign out
- **THEN** the menu has no Switch user entry, `DELETE /api/session` is sent once, and the sign-in page with the Sign in button is shown

### Requirement: Signing in again after 401
When an `/api` call other than `/api/session` answers 401 while the app shows a signed-in provider user, the renderer
SHALL navigate once to `/auth/sign-in?returnUrl=<current path and query>`. It MUST NOT navigate more than once per page
load. Without the provider a 401 keeps today's behaviour.

#### Scenario: Expired provider session
- **GIVEN** a mocked provider session for a signed-in user whose next `GET /api/data/catalogue/Product` answers 401
- **WHEN** the user opens the Products list
- **THEN** the browser navigates to `/auth/sign-in?returnUrl=%2Fcatalogue%2Fproduct` exactly once

#### Scenario: Without the provider unchanged
- **GIVEN** a mocked runtime without the provider whose pending approvals call answers 401
- **WHEN** the user opens My approvals
- **THEN** the page shows `Sign in to use this application.` and the browser does not navigate to `/auth/sign-in`

### Requirement: XSRF header on unsafe calls
The renderer SHALL send the value of cookie `XSRF-TOKEN` in header `X-XSRF-TOKEN` on every `POST`, `PUT`, `PATCH` and
`DELETE` to the runtime, through Angular's built-in XSRF support, and on no `GET`.

#### Scenario: Header sent
- **GIVEN** a mocked provider session and cookie `XSRF-TOKEN=abc`
- **WHEN** the user creates a Brand and then lists Brands
- **THEN** the `POST` carries `X-XSRF-TOKEN: abc` and the `GET` carries no `X-XSRF-TOKEN`

### Requirement: Provider sign-in end to end
A Playwright test SHALL sign in through the development server against the real runtime started with `--identity oidc`, in both viewport projects.

#### Scenario: Manager signs in through the development server
- **GIVEN** the sample runtime with `--identity oidc` pointed at the development server
- **WHEN** the user presses Sign in, picks manager.dev on the development server's page and returns
- **THEN** the user menu shows `manager.dev`, the activity navigation shows `Catalogue`, `Customers` and `Approvals`, and after Sign out the sign-in page with the Sign in button is shown and `GET /api/data/catalogue/Product` is 401

### Requirement: Parameter form on list and report pages
A page with `params` SHALL show a parameter form above the grid: one control per parameter by type (text, whole
number, decimal text, Yes/No/blank for bool, date, date and time, a lookup for `ref` or an id field without
`lookup`), required ones marked. Apply MUST send each filled value as `p.<name>` in the API text form, return to page
1, and keep views and filters.

#### Scenario: Apply a parameter
- **GIVEN** mocked metadata where `ProductList` has the decimal parameter `maxPrice`
- **WHEN** the user enters `250` in Max price and presses Apply
- **THEN** the list is requested with `p.maxPrice=250&page=1`, and the view and user filters already applied are still sent

#### Scenario: Empty value not sent
- **GIVEN** the user cleared Max price
- **WHEN** the user presses Apply
- **THEN** the request carries no `p.maxPrice`

#### Scenario: Server error on a parameter
- **GIVEN** a mocked list endpoint answering 422 with `{ field: "p.maxPrice", code: "paramInvalid", message: "Max price needs a number such as 12.50." }`
- **WHEN** the user applies a value
- **THEN** the message is shown at the Max price control

### Requirement: Required parameters before rows
While a required parameter has no value the page SHALL send no data request and show `Fill in the required
parameters to see rows.`; the form MUST refuse to apply a value that does not fit its type, with the message the
server would give, so it never sends what the server refuses for format.
#### Scenario: Report waits for its parameter
- **GIVEN** mocked metadata where `BrandSummaryReport` has the required decimal parameter `minPrice`
- **WHEN** the user opens the report
- **THEN** no request to `/api/list/catalogue/BrandSummaryReport` is sent and the page shows the fill-in message

#### Scenario: Invalid number not sent
- **WHEN** the user enters `12,50` in Min price and presses Apply
- **THEN** no request is sent and the control shows `Min price needs a number such as 12.50.`

### Requirement: Client parameter boundary validation
The form MUST reject signed Int64/ref/decimal overflow, invalid UTC year range and nonzero submillisecond datetime
precision before sending a request (decided during apply). It MUST inspect fractional digits before JavaScript Date
can truncate them, and preserve accepted numeric strings without JavaScript Number precision loss.

#### Scenario: Numeric overflow is not sent
- **GIVEN** integer, reference and decimal query parameters
- **WHEN** the user supplies values outside the server's numeric ranges and presses Apply
- **THEN** no data request is sent and each control shows the normal D9 message; accepted boundary strings are sent unchanged

#### Scenario: Submillisecond datetime is not sent
- **GIVEN** a datetime query parameter
- **WHEN** the user applies a local datetime with nonzero digits finer than milliseconds
- **THEN** no data request is sent and the control shows the normal D9 datetime message

### Requirement: Client reference parameter error wording
Reference errors MUST use `targetLabel.text`, lower-cased, for the target name when that metadata is present
(decided during apply); older metadata without it retains the parameter-label fallback.

#### Scenario: Reference target wording
- **GIVEN** a reference parameter labelled Supplier with `targetLabel.text: Brand`
- **WHEN** the user applies an invalid reference id without a lookup control
- **THEN** no data request is sent and the control shows `Supplier needs the id of a brand.`

### Requirement: Report template
A page with template `report` SHALL show its title, the parameter form and a read-only grid of its columns in the
order the server returns rows: no sort headers, no pager, no row links, no create or record actions. Cells use the
column formats of the list template. With `truncated: true` it MUST show `Showing the first <n> rows.`

#### Scenario: Report rows
- **GIVEN** a mocked report answering `{ items: [ { brand: "Lumina", products: 2, averagePrice: "150.01" } ], truncated: false }`
- **WHEN** the user applies Min price `0`
- **THEN** the grid shows Lumina, 2 and 150.01, rows are not links, and there are no action buttons or sort controls

#### Scenario: Truncated report
- **GIVEN** a mocked report answering 2 items and `truncated: true`
- **WHEN** the report is shown
- **THEN** the page shows `Showing the first 2 rows.`

#### Scenario: Empty report
- **GIVEN** a mocked report answering no items
- **WHEN** the report is shown
- **THEN** the page shows `No rows.` and no create action

### Requirement: Report on the real runtime
A Playwright test SHALL run the sample's report and the Products Max price parameter against the real runtime in
both viewport projects: as manager.dev the report shows rows for the test's own brands; as sales.dev the navigation
has no `Brand summary report`.

#### Scenario: Manager runs the report
- **GIVEN** the runtime serving the sample, a brand created by the test with two products priced 100.00 and 200.02, signed in as `manager.dev`
- **WHEN** the user opens `Brand summary report` from the navigation and applies Min price `0`
- **THEN** the row of the test's brand shows 2 products and 150.01

#### Scenario: Sales does not see the report
- **GIVEN** the user signed in as `sales.dev`
- **WHEN** the navigation is shown
- **THEN** it has no `Brand summary report` item

#### Scenario: Max price on the Products list
- **GIVEN** products created by the test priced 100.00 and 999.00, signed in as `manager.dev`
- **WHEN** the user filters by the test's SKU prefix and applies Max price `500`
- **THEN** only the 100.00 product of the test is listed

### Requirement: Semantic component presentation
Every renderer template SHALL use shared semantic component classes for presentation, with utility classes retained only for layout. Colours MUST use token utilities, never raw palette colours or literal colour values. Shared classes SHALL be defined once using `@apply` inside the global `@layer components`; component-local styles MUST NOT contain `@apply`.

#### Scenario: Shared classes cover the renderer
- **GIVEN** all templates, host classes, class constants and conditional classes under web/src/app
- **WHEN** their styling is inspected and representative pages are rendered
- **THEN** buttons, fields, labels/errors, cards, badges, tables, dialogs, alerts, toolbars, nav items, activity items, panels and status bars use the global component layer, without presentation utility strings in markup

#### Scenario: Intent mapping
- **GIVEN** record actions with primary, neutral and danger intents
- **WHEN** their buttons and corresponding status badges are rendered
- **THEN** the compiled classes select the intended token-based variants, with neutral actions using the secondary button variant

### Requirement: Palette build guard
The normal frontend build SHALL run a dependency-free Node source check before Angular compilation and fail with file:line diagnostics on raw palette colours in renderer templates or their class-producing helpers. Existing dependency versions other than the two Tailwind packages MUST remain unchanged; the only other package.json change SHALL wire this guard into the build script.

#### Scenario: Palette violation stops the build
- **GIVEN** a renderer class containing `hover:bg-blue-500`, `dark:text-white`, `backdrop:bg-black/40` or an arbitrary literal colour
- **WHEN** the build command runs
- **THEN** it exits nonzero before Angular compilation and names the source file and line

#### Scenario: Semantic and layout classes accepted
- **GIVEN** semantic component classes and layout utilities such as `flex`, `gap-2` and `md:w-64`
- **WHEN** the source check runs
- **THEN** it succeeds without treating semantic primary tokens as Tailwind's built-in palette

### Requirement: Light dark and system preference
The renderer SHALL offer Light, Dark and System modes, defaulting to System and persisting the chosen preference in localStorage. The effective mode SHALL set html's data-theme and color-scheme before first paint. System mode SHALL follow prefers-color-scheme changes; explicit modes MUST ignore them. Invalid stored values SHALL mean System, and storage failures MUST NOT prevent boot or interaction.

#### Scenario: First paint follows the OS
- **GIVEN** dark OS preference and no stored choice
- **WHEN** the app document loads with Angular JavaScript delayed
- **THEN** html has data-theme dark and dark color-scheme before the application boots

#### Scenario: Explicit choice persists
- **GIVEN** dark OS preference
- **WHEN** the user selects Light and reloads
- **THEN** html remains light, the selected control says Light and later OS changes do not override it

#### Scenario: Return to System
- **GIVEN** a stored explicit choice
- **WHEN** the user selects System and the OS mode changes
- **THEN** the effective mode changes with the OS and System stays the persisted preference

#### Scenario: Storage unavailable
- **GIVEN** localStorage reads and writes throw, or a stored mode is invalid
- **WHEN** the renderer starts and the user selects a mode
- **THEN** it remains usable, startup falls back to System, and a selected mode works for the current page lifetime

### Requirement: Readable mode tokens
Default tokens and the sample model theme SHALL provide readable foreground/background pairs in both modes. Normal text MUST reach at least 4.5:1 contrast and large text at least 3:1; interactive focus indicators MUST remain visible against adjoining surfaces. Dark mode MUST override every colour token used by the renderer, including hover, focus, muted, success and warning states.

#### Scenario: Contrast matrix
- **GIVEN** default and sample themes in both modes
- **WHEN** the rendered text/surface pairs for controls, links, badges, errors, navigation and status are measured
- **THEN** normal text pairs meet 4.5:1 and large text pairs meet 3:1, including muted text on dark surfaces and primary button text

### Requirement: Activity sidebar and title shell
The shell SHALL show one activity icon button per metadata navigation group in metadata order, a sidebar containing only the selected group's pages/views, a slim title row with app label and current page title, and a bottom status bar with model commit and user roles. It MUST replace the old header/top navigation without changing routes, page content, permission filtering or page actions.

#### Scenario: Select a group
- **GIVEN** Manager metadata with Catalogue, Customers and Approvals
- **WHEN** the user activates Customers
- **THEN** the sidebar lists Customers' items only and activating Customers opens its existing page route

#### Scenario: Current page and view
- **GIVEN** Catalogue selected with Products and Draft products links
- **WHEN** Draft products is opened
- **THEN** only that link has nav-item-active and aria-current page, and Products is not current; a product detail without a view keeps Products current

#### Scenario: Deep link and roles change
- **GIVEN** a direct link to a customer detail page, followed by a dev-user switch that removes that group's visibility
- **WHEN** metadata and routes refresh
- **THEN** the corresponding group is initially selected, stale inaccessible selection is discarded after the switch, and only the new metadata's groups/items are exposed

### Requirement: Collapsible responsive panel
Clicking the selected activity icon or the panel collapse button SHALL collapse the panel, with the desktop collapse preference persisted across reloads. Selecting another group SHALL open its panel. Below `md` the activity bar SHALL remain visible and the panel SHALL be an overlay initially closed; navigation, Escape or backdrop activation SHALL close it without changing the persisted desktop preference.

#### Scenario: Desktop collapse survives reload
- **GIVEN** a desktop with Catalogue's panel open
- **WHEN** its active icon is clicked and the page reloads
- **THEN** the panel remains collapsed; activating that icon again opens it

#### Scenario: Phone navigation
- **GIVEN** a phone viewport and closed panel
- **WHEN** the user opens Catalogue and activates Brands
- **THEN** Brands opens and the overlay closes while the activity bar stays visible

#### Scenario: Escape and resize
- **GIVEN** a mobile overlay opened from an activity button
- **WHEN** Escape is pressed
- **THEN** the overlay closes, focus returns to its invoking activity button and the desktop collapse preference is unchanged after resizing

### Requirement: Accessible shell controls
The activity and page navigation SHALL have distinct labelled nav landmarks. Group buttons SHALL expose their label, aria-pressed for selection, aria-expanded for panel visibility and aria-controls. All controls SHALL support keyboard operation and token-based visible focus. An open phone overlay MUST contain keyboard focus, make background content inert, and restore focus on dismissal; navigation SHALL move focus to the new page heading.

#### Scenario: Keyboard-only navigation
- **GIVEN** a phone viewport
- **WHEN** the user tabs to a group button, activates it with Enter or Space, tabs through the panel, then presses Escape
- **THEN** focus stays inside the overlay while open, its state is announced and focus returns to the invoking group button on dismissal

### Requirement: Shared dialog dismissal focus
Confirmation, command-input and approval dialogs SHALL restore focus to their connected, enabled, non-inert invoking control after Escape or Cancel, without sending a write. Dialog teardown MUST tolerate an unavailable invoker and MUST NOT steal focus already moved to another meaningful control.

#### Scenario: Cancel a shared dialog
- **GIVEN** a confirmation, command-input or approval dialog opened by an available control
- **WHEN** the user presses Escape or chooses Cancel
- **THEN** the dialog closes, focus returns to the invoking control, and no write is sent

#### Scenario: Invoker is unavailable
- **GIVEN** the invoking control was removed, disabled or made inert while a dialog was open
- **WHEN** the dialog closes
- **THEN** teardown does not throw or attempt to focus that unavailable control

#### Scenario: Focus was deliberately moved elsewhere
- **GIVEN** focus has moved to another meaningful control before dialog teardown
- **WHEN** the dialog is removed
- **THEN** teardown does not steal that focus

### Requirement: Navigation icon rendering
Each group SHALL render its declared icon from the fixed schema vocabulary using bundled SVG data, without an npm icon package. An omitted icon SHALL render the first character of its label. SVGs SHALL be decorative inside the labelled button; unknown names from an older or mismatched server SHALL fall back to the character rather than injecting markup.

#### Scenario: Known and omitted icons
- **GIVEN** Catalogue with icon package and Customers without icon
- **WHEN** the activity bar renders
- **THEN** Catalogue shows the bundled package SVG and Customers shows C, with both buttons named from their metadata labels

#### Scenario: Enum coverage
- **GIVEN** every allowed icon name in the UI schema
- **WHEN** renderer icon coverage checks run
- **THEN** every name has a nonempty bundled SVG definition

### Requirement: Preserve renderer contracts during restyling
The shell and template migration MUST preserve every existing data-testid and feature behaviour, including dev switching, sign-out, notification refresh, views, forms and record actions. Existing tests SHALL change only for dependencies on the replaced shell/header/navigation; feature assertions MUST NOT be removed, weakened or skipped.

#### Scenario: Existing suite with new shell interactions
- **GIVEN** the existing desktop and phone Playwright suite
- **WHEN** tests open the relevant activity group or mobile panel before using its links
- **THEN** all existing feature assertions still pass, alongside new shell and mode tests

### Requirement: Stacked sections
The form and detail templates SHALL render a section with `layout: stacked` as one field per line, in section order, in a column narrower than a grid section. A grid section keeps two columns from the medium breakpoint up.

#### Scenario: Order amounts
- **GIVEN** an order detail page whose `Amounts` section is stacked with subtotal, total excl VAT, total VAT and total
- **WHEN** the page is opened on a desktop viewport
- **THEN** the four fields appear one below the other in that order, and each input is narrower than an input of a grid section

### Requirement: Record keys in the renderer
The renderer SHALL treat a record id and a reference id as a number or a string, build every record URL and API path
with `encodeURIComponent(String(id))`, and compare ids with `String()` on both sides.

#### Scenario: Detail of a string-keyed record
- **GIVEN** a list of territories whose keys are `EU/WEST,2` and `A B`
- **WHEN** the user opens each row
- **THEN** each detail route's last path segment decodes to the row's key, the record request goes to `/api/data/sales/Territory/EU%2FWEST%2C2` and `/api/data/sales/Territory/A%20B`, and each page shows its record

#### Scenario: Lookup keeps a string reference selected
- **GIVEN** a form with a reference to a uuid-keyed shipper already set
- **WHEN** the lookup options load
- **THEN** the option with that shipper's uuid shows as selected

### Requirement: Assigned key inputs
A form field with `key: true` in metadata SHALL be an input when creating a record and read-only when the record exists.

#### Scenario: Create a territory with its code
- **GIVEN** the create form of `Territory`, whose `id` field has `key: true`
- **WHEN** the user enters `EU/WEST`, fills the other fields and saves
- **THEN** the request body holds `id` `"EU/WEST"` and the browser shows the detail route whose last path segment is `EU%2FWEST`

#### Scenario: Edit keeps the key read-only
- **GIVEN** territory `EU/WEST` opened for editing
- **WHEN** the form is shown
- **THEN** the `id` field shows `EU/WEST` and cannot be changed

### Requirement: String keys on the real runtime
The brownfield smoke tests SHALL open, create and edit records of the legacy-orders sample's string-keyed and
uuid-keyed entities on the real runtime.

#### Scenario: Territory with a slash and a comma
- **GIVEN** the legacy-orders runtime on its SQLite fixture
- **WHEN** the test opens territory `EU/WEST,2` from the list
- **THEN** the URL's last path segment decodes to `EU/WEST,2`, and the detail page shows that territory and its shipper
