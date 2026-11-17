# model-themes Specification

## Purpose
Lets model authors select runtime branding through a validated CSS-variable file without rebuilding the renderer or changing application behaviour.

## Requirements

### Requirement: Manifest theme selection
The manifest SHALL accept optional `theme: <name>` with a name matching `^[a-z][a-z0-9-]*$`, selecting exactly `themes/<name>/theme.css` relative to the model folder. Omission SHALL use renderer defaults. A malformed name MUST fail schema validation at its manifest value; a missing, unreadable or escaping selected file MUST fail model loading. Unselected theme folders SHALL have no effect.

#### Scenario: Selected theme
- **GIVEN** schemaVersion 1, `theme: backoffice` and a valid `themes/backoffice/theme.css`
- **WHEN** the model is validated
- **THEN** the selected file is checked and validation succeeds without a format-version change

#### Scenario: Missing selected file
- **GIVEN** `theme: backoffice` without its stylesheet
- **WHEN** the model is validated
- **THEN** validation fails with KARU607 at the theme value in app.yaml, naming `themes/backoffice/theme.css`

#### Scenario: Path traversal refused
- **GIVEN** `theme: ../outside`
- **WHEN** the model is loaded
- **THEN** a positioned schema error rejects the value and no outside file is read

#### Scenario: Link escaping the model
- **GIVEN** a selected theme path whose directory or file is a symbolic link escaping the model folder
- **WHEN** the model is loaded
- **THEN** KARU607 refuses the path without reading the target

### Requirement: Bounded regular theme resources
The selected stylesheet MUST be a regular file of at most 256 KiB of raw bytes. Larger files and non-regular Unix files MUST be refused as KARU607 `unreadable` without a potentially blocking read. These checks SHALL run on every read, including after replacement. When the platform can establish their type, empty and readable read-only regular files SHALL remain valid inputs. Request-time refusal SHALL return 422 with an empty CSS body.

#### Scenario: Size limit
- **GIVEN** a selected regular theme file containing otherwise valid CSS
- **WHEN** its raw size exceeds 256 KiB
- **THEN** loading fails with KARU607 `unreadable` at the manifest theme value, while a file at the limit is accepted if its CSS is valid

#### Scenario: FIFO replacement is refused without blocking
- **GIVEN** a valid selected stylesheet has been read successfully
- **WHEN** it is replaced with a Unix FIFO and read again
- **THEN** the read finishes with KARU607 `unreadable` without waiting for a pipe writer, and no stale stylesheet is returned

#### Scenario: Regular-file compatibility and restoration
- **GIVEN** working platform file-type detection and a selected empty or readable read-only regular stylesheet, or a FIFO replaced by a valid regular stylesheet
- **WHEN** it is read
- **THEN** the regular file is accepted if its CSS is valid

### Requirement: File-type detection fails closed
If the platform cannot establish that a selected stylesheet is regular, the reader MUST refuse it as KARU607 `unreadable` rather than open an unclassified path. This includes unavailable or blocked native type queries and unsupported Unix platforms, even when the selected file is otherwise valid.

#### Scenario: Type query is unavailable
- **GIVEN** a selected regular stylesheet on a platform whose required native file-type query is absent, blocked or fails
- **WHEN** the shared reader runs
- **THEN** it reports KARU607 `unreadable` at the manifest theme value without opening the file

### Requirement: Restricted theme declarations
A theme SHALL contain only blank lines, comments, `:root` and `[data-theme="dark"]` blocks, and custom-property declarations within those blocks. Other selectors, ordinary properties, at-rules, nested blocks and unsafe values MUST be rejected. Validation SHALL be line-oriented, with no CSS parser dependency, and MUST reject unclosed blocks, comments or declarations.

#### Scenario: Brand in both modes
- **GIVEN** a theme with `:root` and `[data-theme="dark"]` blocks containing `--color-primary-600` values
- **WHEN** it is validated
- **THEN** validation succeeds, preserving each mode's value

#### Scenario: Ordinary CSS refused
- **GIVEN** a theme with `body {` on line 3 or `color: red;` within an allowed block on line 3
- **WHEN** it is validated
- **THEN** KARU608 identifies the stylesheet and line 3 and explains the allowed format

#### Scenario: Unsafe values refused
- **GIVEN** a custom-property value containing `url(`, `@import`, `expression(`, a backslash escape or a declaration-breaking brace
- **WHEN** the theme is validated
- **THEN** KARU608 identifies the offending stylesheet line and the value is refused

#### Scenario: Line grammar
- **GIVEN** a selected theme
- **WHEN** a selector and declaration share one line, a declaration lacks its semicolon, or the file ends with an open block
- **THEN** KARU608 identifies the invalid line or opening line of the incomplete construct

### Requirement: Theme diagnostics
`karu validate` SHALL include theme diagnostics with a model-relative file, one-based line and column and the normal diagnostic code/severity format, and SHALL exit 1 on any theme error. Invalid selected themes MUST prevent runtime startup with the normal model-error exit 2.

#### Scenario: Invalid theme from the CLI
- **GIVEN** `themes/backoffice/theme.css` contains an invalid declaration on line 4
- **WHEN** `karu validate` runs
- **THEN** it exits 1 and prints KARU608 at `themes/backoffice/theme.css:4`, not at an unrelated YAML line

#### Scenario: Startup refuses invalid CSS
- **GIVEN** a model with an invalid selected theme
- **WHEN** the runtime starts
- **THEN** it exits 2 with the theme diagnostic and serves no requests

### Requirement: Theme stylesheet endpoint
The runtime SHALL serve `GET /theme.css` as UTF-8 `text/css` with `Cache-Control: no-store` and `X-Content-Type-Options: nosniff`, independently of metadata caching and sign-in. Without a selected theme it SHALL return 200 with an empty CSS body. The endpoint MUST work with or without a renderer web root and MUST NOT return SPA HTML or a web-root file at that path.

#### Scenario: No theme
- **GIVEN** a running model without `theme`
- **WHEN** `/theme.css` is requested before sign-in
- **THEN** it answers 200 with an empty CSS body and the stated CSS and cache headers

#### Scenario: Theme takes precedence over static files
- **GIVEN** a selected model theme and a web-root file also named theme.css
- **WHEN** `/theme.css` is requested
- **THEN** the model theme is returned, not the static file or index.html

### Requirement: Theme edits need only browser reload
Each theme request SHALL read and validate the selected stylesheet again. A valid edit MUST become visible after browser reload without a renderer rebuild or runtime restart. If the selected file becomes invalid, unreadable, missing or escaping after startup, the runtime MUST serve no theme bytes, answer 422 with an empty CSS body and log the positioned diagnostic, without stopping other requests.

#### Scenario: Valid edit on a running process
- **GIVEN** a running runtime and browser displaying the selected theme
- **WHEN** its primary colour changes validly on disk and the browser reloads
- **THEN** the new colour is rendered with the same runtime process and renderer build

#### Scenario: Invalid replacement fails closed
- **GIVEN** a valid theme served once
- **WHEN** it is replaced by CSS containing a forbidden selector and requested again
- **THEN** `/theme.css` returns 422 with an empty CSS body and a positioned log diagnostic, never the invalid or stale previous CSS

### Requirement: Renderer theme precedence
The renderer SHALL load `/theme.css` after its compiled stylesheet. Theme variable overrides MUST win over renderer defaults in light and dark modes; absent or refused theme CSS SHALL leave renderer defaults usable. Selecting another theme in app.yaml MAY require runtime restart; editing the already selected CSS MUST NOT.

#### Scenario: Both mode overrides win
- **GIVEN** a theme changing primary colours in both allowed selectors
- **WHEN** the built renderer is opened in each mode
- **THEN** its primary button uses that mode's model theme value rather than the compiled default

#### Scenario: Unavailable theme response
- **GIVEN** `/theme.css` answers 422 with empty CSS
- **WHEN** the app loads
- **THEN** the renderer remains usable with its default tokens and mode selection
