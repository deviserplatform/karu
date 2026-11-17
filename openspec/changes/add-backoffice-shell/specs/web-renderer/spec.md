# Web renderer delta

## MODIFIED Requirements

### Requirement: Responsive layout and theme
The templates SHALL be usable at 390 px and 1280 px wide (cards below `md`, tables from `md`). Colours, font and radius MUST come from semantic CSS variables with light and dark defaults and optional model-theme overrides. Tailwind SHALL scan only renderer sources, preserving `source(none)` and `@source "./app"`.

#### Scenario: Phone width
- **GIVEN** a 390 px wide viewport
- **WHEN** the Products list is shown
- **THEN** each product is a card and no horizontal scrolling is needed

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

### Requirement: Provider header
With `"identity":"oidc"` and a signed-in user the activity bar user menu SHALL show the user's name and roles and a Sign out control, and no Switch user section. Sign out SHALL send `DELETE /api/session` and then open the start page, which shows the sign-in page. The status bar SHALL also show the user's roles.

#### Scenario: Sign out
- **GIVEN** a mocked provider session for `Maria Manager` with roles Manager and Sales
- **WHEN** the user opens the user menu and presses Sign out
- **THEN** the menu has no Switch user entry, `DELETE /api/session` is sent once, and the sign-in page with the Sign in button is shown

### Requirement: Provider sign-in end to end
A Playwright test SHALL sign in through the development server against the real runtime started with `--identity oidc`, in both viewport projects.

#### Scenario: Manager signs in through the development server
- **GIVEN** the sample runtime with `--identity oidc` pointed at the development server
- **WHEN** the user presses Sign in, picks manager.dev on the development server's page and returns
- **THEN** the user menu shows `manager.dev`, the activity navigation shows `Catalogue`, `Customers` and `Approvals`, and after Sign out the sign-in page with the Sign in button is shown and `GET /api/data/catalogue/Product` is 401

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

## ADDED Requirements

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
