# Karu web renderer

Angular renderer of the effective UI metadata (see `docs/adr/0008`). Generated with
[Angular CLI](https://github.com/angular/angular-cli) 22.2.4; styling is Tailwind CSS 4.3 (`tailwindcss`
and `@tailwindcss/postcss`, both `~4.3.0`) behind a single global component layer.

## Commands

```bash
npm ci                                  # install
npm run build                           # palette guard, then ng build  -> dist/karu-web/browser
npx playwright test                     # end-to-end suite (needs the build; see e2e/serve.sh)
ng serve                                # development server on http://localhost:4200/ (proxy.conf.json)
```

Frontend gate (from the repository root): `(cd web && npm ci && npm run build && npx playwright test)`.
Playwright needs Chromium and its system libraries; without sudo it picks up libraries unpacked into the
git-ignored `web/.pw-libs/` (see `playwright.config.ts`).

## Styling model

`src/styles.css` is the only place presentation is defined:

- `@import 'tailwindcss' source(none); @source "./app";` Tailwind scans only the renderer sources, never
  metadata. `@custom-variant dark (&:where([data-theme=dark], [data-theme=dark] *));` is preserved verbatim.
- **Tokens** are semantic CSS variables (`--color-*`, `--font-sans`, `--radius-card`). Light values are in
  `@theme static`; dark values are in `@layer theme { html[data-theme='dark'] { … } }`, and `color-scheme`
  follows the mode (`@layer base`). Because model themes (`/theme.css`) are unlayered they beat both. Every
  colour token needs a light and a dark value. The primary scale keeps its names, but in dark mode
  `primary-700` is a readable *foreground* and `primary-hover` is the hover surface of `primary-600`.
- **Components** live once under `@layer components` and are built with `@apply` of primitive token utilities
  only. Component-local styles must not use `@apply`.
- Templates carry the semantic classes below plus **layout utilities only**: display, flex/grid, alignment
  (including `text-left|center|right`), spacing, sizes, positioning, overflow/wrapping (`truncate`,
  `break-*`, `whitespace-*`), `sr-only` and responsive (`sm:`…`2xl:`, `max-*`, `first:`/`last:`) variants.
  Colours, borders/radii, typography, shadows, opacity, cursor and any state variant (`hover:`, `focus:`,
  `disabled:`, `aria-*:`, `dark:` …) belong in the component layer. Spacing utilities in markup override
  the component defaults (utilities come after components), e.g. `btn btn-primary px-4 py-2`.

### Token names

Colour tokens (each with light and dark value): `primary-50|100|500|600|700`, `primary-hover`, `on-primary`,
`surface`, `canvas`, `ink`, `muted`, `line`, `link`, `hover`, `focus`, `sidebar`, `activity`, `on-activity`,
`dialog-backdrop`, `danger`, `danger-soft`, `on-danger`, `success`, `success-soft`, `on-success`, `warning`,
`warning-soft`, `on-warning`. Shared (non-colour): `font-sans`, `radius-card`.

### Component vocabulary

| Group | Classes |
| --- | --- |
| Shell | `renderer-shell` (host: canvas/ink/font), `activity-bar`, `activity-item` (selected = `aria-pressed="true"`), `panel` (sidebar), `scrim` (mobile overlay backdrop), `title-row`, `status-bar`, `nav-heading`, `nav-item`, `nav-item-active` (`routerLinkActive`; aria-current stays an attribute), `count-badge` |
| Menus, lookup | `menu`, `menu-heading`, `menu-item` (`aria-checked="true"` marks the chosen mode), `lookup-options`, `lookup-option` (`aria-selected="true"`) |
| Buttons | `btn` + one of `btn-primary`, `btn-secondary` (neutral intent), `btn-danger`, `btn-ghost`; modifiers `btn-sm` (row actions), `btn-icon` |
| Controls | `input`, `select`, `input-sm` (compact filter/parameter controls, add to `input`/`select`), `checkbox`, `field-label`, `field-required`, `field-error`; invalid = `aria-invalid="true"` on the control, disabled = `disabled` |
| Surfaces | `card` (padding is layout: `p-3`/`p-4`), `empty-state`, `alert-error`, `alert-success`, `badge` + `badge-primary|neutral|danger|success|warning`, `chip`, `chip-remove`, `unread-dot` (size is layout), `dialog` (native `<dialog>`, includes the `dialog-backdrop` token for `::backdrop`), `toolbar`, `pager` |
| Tables, rows | `data-table` (descendant `th`/`td`/row hover/sort button; right-align numerics with `numeric-value`), `row-divider`, `row-link` (clickable row/card), `card-field` (label/value row of a phone card) |
| Pills, progress | `view-link`, `view-link-current`, `progress-step`, `progress-step-current`, `progress-step-done` |
| Typography | `page-heading`, `section-heading`, `subsection-heading`, `text-subtle`, `text-label`, `text-small`, `text-strong`, `text-medium`, `text-link`, `numeric-value` (right-aligned tabular figures) |

Status badge mapping for existing approval states: `Pending`/`Active` → `badge-primary`, `Approved` →
`badge-success`, `Rejected` → `badge-danger`, `Waiting`/`Skipped`/`Cancelled` → `badge-neutral`. Action
intents: `primary` → `btn-primary`, `danger` → `btn-danger`, neutral/missing → `btn-secondary`.

A missing selector is a foundation amendment (edit `src/styles.css` and `scripts/check-component-classes.mjs`
`VOCABULARY` together), never a local style.

## Palette guard and component contract

Both checkers are plain Node (stdlib only) and run from `web/`:

```bash
node scripts/check-template-colours.mjs                       # palette guard: every source under src/app
node scripts/check-template-colours.mjs --root <dir>          # another source tree (tests use temporary trees)
node scripts/check-template-colours.mjs --files <file>...     # only these files

node scripts/check-component-classes.mjs                      # full tree: semantic-vs-layout contract + global styles
node scripts/check-component-classes.mjs --files src/app/templates/list-template.ts src/app/templates/report-template.ts
node scripts/check-component-classes.mjs --list               # the defined vocabulary
node --test scripts/check-template-colours.test.mjs scripts/check-component-classes.test.mjs   # unit tests
```

Diagnostics are `file:line:col: error CODE: message` on stderr; exit 0 clean, 1 violations, 2 usage error.

- `check-template-colours.mjs` (codes `COL001`–`COL004`) rejects, in `.ts`, `.html` and component `.css`, including
  class constants, conditional strings, `host` and `[class]`/`[class.x]` bindings: built-in palette utilities in
  any variant chain/opacity form (`hover:bg-blue-500`, `dark:text-white`, `bg-red-500/50`), `black`/`white`
  utilities (`backdrop:bg-black/40`), arbitrary literal colours (`bg-[#fff]`, `text-[rgb(…)]`, `[color:red]`),
  inline colour styles, literal colour attributes (`fill="#fff"`), colour literals in component css and any
  component-local `@apply`. Semantic names such as `primary-600`, `badge-neutral` or `bg-dialog-backdrop` are
  not palette utilities. It is wired into `npm run build` (`node scripts/check-template-colours.mjs && ng build`),
  so a violation stops the build before Angular compilation.
  **A direct `npx ng build` / `ng serve` bypasses the guard**; `npm run build` is the supported guarded command.
- `check-component-classes.mjs` (codes `CC001`–`CC019`) checks the source contract: no presentation utility or
  state variant in markup (`CC001`), no class that is neither defined in the component layer nor a layout utility
  (`CC002`), no local `@apply` (`CC003`) and no per-component redefinition of a global class (`CC013`); it always
  verifies `src/styles.css` too (each vocabulary class defined once under `@layer components`, `@apply` only there
  and only of primitive utilities, every colour token with light and dark values, dark overrides inside
  `@layer theme`, `color-scheme`, the preserved Tailwind directives). `--no-global` skips the stylesheet part.

### Incremental migration

Template groups migrate whole files. After migrating a file set, run the scoped checks:

```bash
node scripts/check-template-colours.mjs --files <migrated files>
node scripts/check-component-classes.mjs --files <migrated files>
```

The full-tree `check-component-classes.mjs` is expected to fail until every template is migrated (it must pass
after the template groups merge and at final integration); `check-template-colours.mjs` must pass at all times.

## Contrast verification

`e2e/contrast-helpers.ts` resolves computed colours (OKLCH included) to sRGB through a canvas, composites over the
real backing surface and computes WCAG ratios: `relativeLuminance`, `contrastRatio`, `composite`,
`resolveColour(page, css)`, `tokenColour(page, '--color-ink')`, `setMode(page, 'light'|'dark')`,
`measureText(locator)`, `expectTextContrast(locator, min = 4.5)`, `measureFocus(locator)`,
`expectFocusIndicator(locator, min = 3)` and `expectPairs(page, specs)`. `e2e/component-layer.spec.ts` measures the
default token/class matrix in both modes (text pairs 4.5:1, focus indicators 3:1; disabled controls exempt) on a
specimen page that links only the production stylesheet.

## Persistence keys and themes

### Isolated edit/reload proof

After `dotnet build Karu.slnx` at the repository root, run from `web/`:

```bash
npm ci && npm run build && npx playwright test e2e/theme-reload.spec.ts
```

Each desktop/phone test copies the complete built sample (preserving extension timestamps) under `TMPDIR`,
migrates its own SQLite database and starts the existing runtime binary on an unused loopback port. It uses
the already-built renderer, never rebuilds/restarts between measurements, and never edits the tracked sample
or the shared smoke database. The proof records both modes' actual primary colours, unchanged renderer/runtime
hashes and PID, 422/empty CSS plus usable defaults after a forbidden edit, and recovery after restoration.
The selected manifest name remains fixed until runtime restart. Owned child processes and temporary files are
cleaned in `finally`, including when a test callback fails; shutdown and readiness waits are bounded. The usual
Playwright webServer still starts for the suite, but these tests do not use its database or fixed port.

Model themes are served at `/theme.css` after the renderer stylesheet and override variables only. Authors of
custom themes are responsible for their contrast; `karu validate` checks syntax and safety only.

| Key | Values | Owner |
| --- | --- | --- |
| `karu.theme` | `light`, `dark`, `system` (anything else, or unreadable storage, means `system`) | `index.html` bootstrap, `core/theme.ts` |
| `karu.sidebar.collapsed` | `true` collapsed; anything else (or unreadable) open. Desktop preference only | `core/shell.ts` |

Every read and write is guarded: a throwing or unavailable `localStorage` never stops boot or interaction, the
state then lives in memory for the page lifetime.

## Shell (add-backoffice-shell)

`src/app/app.ts` composes the shell; `core/shell.ts` (`ShellState`, `resolveGroupKey`, `trapTab`,
`focusPageHeading`) holds selection/collapse/overlay state and `core/theme.ts` (`ThemeService`) the mode. Layout:
activity bar (one button per metadata group, bottom: notification bell, mode picker, user menu), the selected
group's sidebar panel, a title row (`app-title / shell-page-title`), the page and a status bar (`footer-commit`,
`status-roles`).

- **Selection** is the group's stable `label.key` (`data-group-key`). The route decides it on every navigation from
  metadata only: the page's navigation item (the item of the exact `?view=` first), else its `listPage`, else a
  page whose `detailPage`/actions open it, else a list page of its entity. Pages without a group (notifications,
  unknown) keep the current selection while it exists, else the first group; the title row always shows the actual
  server `PageMeta.title`.
- **Panel**: clicking another group selects it and opens its panel without navigating; clicking the selected group
  (or the panel's collapse button) toggles it. Desktop collapse persists in `karu.sidebar.collapsed`. Below `md`
  (48rem) the panel is a transient modal overlay: it starts closed whatever the stored desktop value says, never
  writes storage, and closes on navigation (also to the current route), Escape, backdrop and the collapse button.
  Crossing `md` closes the overlay and applies the desktop preference.
- **Keyboard/focus**: native buttons and links; `aria-pressed` = selected group, `aria-expanded` = panel visible,
  `aria-controls="sidebar-panel"`; the activity nav and the page nav are distinct labelled landmarks. The open
  phone overlay is `role="dialog" aria-modal`, makes the activity bar and the page `inert`, wraps Tab/Shift+Tab,
  returns focus to the invoking button on Escape/backdrop/collapse and focuses the page heading after a
  navigation. The desktop panel is not modal. Menus (mode picker, user menu) close alone on Escape, return focus to
  their button and support arrow keys.
- **Mode**: `index.html` runs a synchronous script in the head, before any stylesheet, that resolves
  `karu.theme` against `prefers-color-scheme` and sets `html[data-theme]` and `color-scheme`; `ThemeService`
  starts from the same rules, persists the *preference*, follows the OS only in `system` and removes its listener
  with its injector. The picker (`theme-toggle`, `theme-options`, `theme-light|dark|system`) also works on the
  sign-in and load-error pages. `<link rel="stylesheet" href="/theme.css">` is the first element of `body`, so it
  follows the compiled stylesheet Angular puts in the head (`data-beasties-skip` keeps the critical-CSS step from
  trying to inline it); it is unlayered and overrides the built-in tokens in both modes.
- **Icons**: `<karu-icon [name]="g.icon" [label]="g.label.text">` from `icons.ts`; unknown or missing names show the
  exact first code point of the label, an empty label a bullet.

### Selector compatibility

Existing `data-testid`s are kept (`app-title`, `nav`, `nav-group`, `user-control`, `user-menu`, `user-name`,
`user-menu-list`, `user-roles`, `switch-*`, `sign-out`, `notification-bell`, `notification-count`, `load-error`,
`footer-commit`). `nav` is the **sidebar** navigation (only the selected group's links, present once metadata has
loaded), and `nav-group` is the visually hidden label inside each activity button. New: `activity-bar`,
`activity-group` (+ `data-group-key`), `sidebar-panel`, `sidebar-title`, `sidebar-collapse`, `sidebar-backdrop`,
`theme-toggle`, `theme-options`, `theme-light|dark|system`, `status-roles`, `shell-page-title`. `page-title`
stays with each template's own heading (one per page). A test that follows a link must open its group first:
`e2e/navigation-helpers.ts` (`openGroup`, `navLink`, `clickNav`, `closePanel`); on a phone it reopens the overlay
after each navigation and dismisses it before touching the page.

Real sample browser setup uses `publishSampleProduct` when an Active product is needed.
It handles ManagerReview and, when declared, FinanceReview with separate dev sessions,
checks the intermediate Draft state, and restores Manager. `decide` remains a single
assignment decision. Mocked approval tests retain their one-step definitions; the
separate compatibility fixture exercises two reviews without changing those mocks.


The actual backoffice sample now declares ManagerReview followed by FinanceReview. For browser use,
sign in finance.dev once before creating a product as manager.dev. Manager approval leaves Draft;
Finance sees FinanceReview in My approvals and its approval publishes. Finance has Product read
permission and no Product write permission. `sample-two-step.spec.ts` checks both decisions and
visibility on desktop and phone with a unique SKU; the original one-step mock suites remain valid.
Model scenarios run separately with `dotnet run --project src/Karu.Cli -- test samples/backoffice`
after `dotnet build Karu.slnx` from the repository root. They use real engines and fake connector
bindings without starting browser, OIDC, jobs or external delivery workers.
