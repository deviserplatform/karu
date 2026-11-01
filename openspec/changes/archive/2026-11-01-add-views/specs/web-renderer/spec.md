## MODIFIED Requirements

### Requirement: Smoke tests per template
Playwright smoke tests SHALL cover the list, form and detail templates, the filter bar, sign-in, record actions and
views at 390 px and 1280 px against the built app served by the real runtime with a freshly migrated database.

#### Scenario: Smoke suite
- **WHEN** the frontend test command runs
- **THEN** list, form, detail, filter, sign-in, action and view tests pass in both viewport projects

#### Scenario: Edit a product end to end
- **GIVEN** the runtime serving the pilot model with one product, and the user signed in as `manager.dev`
- **WHEN** the user opens it from the Products list, changes its price and saves
- **THEN** the detail page shows the new price after a reload, and the list shows it too

#### Scenario: Product lifecycle end to end
- **GIVEN** the runtime serving the pilot model with a Draft product, and the user signed in as `manager.dev`
- **WHEN** the user opens the product, activates `Publish product`, then `Discontinue product` and confirms
- **THEN** the progress shows Active and then Discontinued, and after the second step the fields are read-only

#### Scenario: Views end to end
- **GIVEN** the runtime serving the pilot model with a Draft and an Active product, and the user signed in as `manager.dev`
- **WHEN** the user opens `Draft products` in the navigation, then publishes the Draft product from its row
- **THEN** the list first shows only the Draft product, and after the reload it shows none, while `Active products` shows both

## ADDED Requirements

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
