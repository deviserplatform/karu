# Spec Delta

## ADDED Requirements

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
