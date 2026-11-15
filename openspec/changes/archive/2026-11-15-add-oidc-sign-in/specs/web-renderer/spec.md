## MODIFIED Requirements

### Requirement: Sign-in and user switch
When `GET /api/session` reports access checks on and no user, the renderer SHALL show a sign-in page: with the dev
identity it lists the dev users with their roles and picking one signs in; with the provider it shows one Sign in
button. The header SHALL show the signed-in user with Sign out, and Switch user only with the dev identity. A 404 from
`/api/session` MUST count as access checks off.

#### Scenario: Sign in as a dev user
- **GIVEN** a runtime with access checks on, `"identity":"dev"` and no session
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

## ADDED Requirements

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
With `"identity":"oidc"` and a signed-in user the header SHALL show the user's name and roles and a Sign out control, and
no Switch user section. Sign out SHALL send `DELETE /api/session` and then open the start page, which shows the sign-in
page.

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
A Playwright test SHALL sign in through the development server against the real runtime started with `--identity
oidc`, in both viewport projects.

#### Scenario: Manager signs in through the development server
- **GIVEN** the sample runtime with `--identity oidc` pointed at the development server
- **WHEN** the user presses Sign in, picks manager.dev on the development server's page and returns
- **THEN** the header shows `manager.dev`, the navigation shows `Catalogue`, `Customers` and `Approvals`, and after Sign out the sign-in page with the Sign in button is shown and `GET /api/data/catalogue/Product` is 401
