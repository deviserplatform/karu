# Spec Delta: web-renderer

## MODIFIED Requirements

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

## ADDED Requirements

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
