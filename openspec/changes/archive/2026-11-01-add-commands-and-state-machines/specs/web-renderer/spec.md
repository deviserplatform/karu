# Spec Delta

## MODIFIED Requirements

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

### Requirement: Smoke tests per template
Playwright smoke tests SHALL cover the list, form and detail templates, the filter bar, sign-in and record actions at
390 px and 1280 px against the built app served by the real runtime with a freshly migrated database.

#### Scenario: Smoke suite
- **WHEN** the frontend test command runs
- **THEN** list, form, detail, filter, sign-in and action tests pass in both viewport projects

#### Scenario: Edit a product end to end
- **GIVEN** the runtime serving the pilot model with one product, and the user signed in as `manager.dev`
- **WHEN** the user opens it from the Products list, changes its price and saves
- **THEN** the detail page shows the new price after a reload, and the list shows it too

#### Scenario: Product lifecycle end to end
- **GIVEN** the runtime serving the pilot model with a Draft product, and the user signed in as `manager.dev`
- **WHEN** the user opens the product, activates `Publish product`, then `Discontinue product` and confirms
- **THEN** the progress shows Active and then Discontinued, and after the second step the fields are read-only

## ADDED Requirements

### Requirement: Sign-in and user switch
When `GET /api/session` reports access checks on and no user, the renderer SHALL show a sign-in page listing the dev
users with their roles. Picking one signs in and loads the app. The header SHALL show the signed-in user with a control
to switch user or sign out. A 404 from `/api/session` MUST count as access checks off.

#### Scenario: Sign in as a dev user
- **GIVEN** a runtime with access checks on and no session
- **WHEN** the user opens `/` and picks `manager.dev`
- **THEN** `POST /api/session` is sent with `{ "user": "manager.dev" }`, the start page is shown, and the header shows `manager.dev`

#### Scenario: Switch user
- **GIVEN** the user signed in as `manager.dev`
- **WHEN** the user switches to `warehouse.dev`
- **THEN** the app reloads its metadata, and the navigation no longer shows `Brands`

#### Scenario: Runtime without sessions
- **GIVEN** `/api/session` answers 404
- **WHEN** the user opens `/`
- **THEN** the start page is shown with no sign-in page and no user in the header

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
