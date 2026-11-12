# web-renderer (delta)

## ADDED Requirements

### Requirement: Notification bell
When metadata has `notifications` and a user is signed in, the header SHALL show a bell before the user menu with the
unread count (hidden at 0, `99+` above 99) linking to the page's route. The count SHALL load at start, after each
navigation, on window focus, every 30 s while visible and after marking. A 401 hides the bell; without the block there
is no bell and no request.

#### Scenario: Unread count
- **GIVEN** metadata with `notifications` and the unread endpoint answering `{ "count": 3 }`
- **WHEN** the signed-in user opens the start page
- **THEN** the header shows the bell with `3`, and activating it shows `/notifications`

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
