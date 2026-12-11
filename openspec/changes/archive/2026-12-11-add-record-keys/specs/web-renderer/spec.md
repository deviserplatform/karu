# Spec Delta

## MODIFIED Requirements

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

## ADDED Requirements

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
