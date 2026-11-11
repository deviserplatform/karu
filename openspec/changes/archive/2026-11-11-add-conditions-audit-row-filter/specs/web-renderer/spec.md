# Spec Delta

## ADDED Requirements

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
