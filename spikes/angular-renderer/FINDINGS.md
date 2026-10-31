# Findings: angular-renderer (Phase 0 spike)

Time used: about 45 minutes of the 4-hour box (started 2026-10-28 00:36 CET).
Everything below comes from real runs in this folder. Nothing is committed.

## Verdicts

| # | Question | Verdict |
|---|----------|---------|
| 1 | Routes and navigation built at runtime from a page list, each page picking a compiled template by name | **VALIDATED** |
| 2 | List template: grid from metadata (columns, sort, paging, user filters on allowed columns only) with the CDK table and a stub endpoint | **VALIDATED**: CDK table was enough; AG Grid was not needed |
| 3 | Form template: field types to controls, field rules in the browser, server field error shown | **VALIDATED** |
| 4 | Command buttons shown or hidden by metadata flags (state and role) | **VALIDATED**: flags computed by the server per record |
| 5 | Every class the UI needs is in the built CSS; a class that only appears in metadata JSON is not styled | **VALIDATED**: both halves shown by tests; see the auto-detection surprise |
| 6 | Second theme (colours, font) applied at runtime by swapping CSS variables, no rebuild | **VALIDATED** |
| 7 | One template gives a usable phone and desktop layout | **VALIDATED** at 390 px and 1280 px (screenshots checked by eye); not tested on real devices |
| 8 | Current Angular version; licence issues in the dependency tree | **VALIDATED**: Angular 22.2 is current; no commercial licences; MPL-2.0 and CC-BY-4.0 appear in build-time tools only (details below) |

Final run (2026-10-28, after this file's numbers were taken):

```
npm run build   -> Application bundle generation complete. main 411.47 kB raw / 104.58 kB transfer, styles 14.54 kB raw / 3.31 kB transfer
npx playwright test -> 26 tests: 25 passed (20.5s), 1 skipped
```

The skipped test is the Q5 single-cell check on the phone project. It is skipped on purpose because the phone layout hides the desktop table. The phone project still runs the Q5 coverage test.

## What exists

```
stub/model.mjs        app model + UI overrides, shaped on the yaml-validator pilot (orders.app.yaml / orders.ui.yaml),
                      plus effectiveUi(): computed defaults merged with overrides (ADR-0007)
stub/server.mjs       node:http stub, no dependencies: /api/metadata, /api/queries/:q (sort/page/filter), /api/entities/Order/:id
                      (GET/PUT with server validation), /api/commands/:c, /api/lookups/:entity, /api/i18n/:lang, /api/themes,
                      /themes/*.css (served from ./themes, outside the build), and the built app with SPA fallback
src/app/app.config.ts provideAppInitializer loads metadata, then Router.resetConfig(buildRoutes(meta))
src/app/templates/    registry.ts (name -> compiled component), list-template.ts, form-template.ts, lookup.ts, unknown-template.ts
src/app/core/         metadata.ts (types, MetadataService, SessionService: role/theme/language), decimal.ts, conditions.ts, format.ts
src/styles.css        Tailwind v4: source(none) + @source "./app", one @source inline() safelist entry, @theme static tokens
themes/ocean.css      second brand: CSS variables only
e2e/*.spec.ts         Playwright: list.spec, form.spec, css-coverage.spec; projects "desktop" 1280x800 and "phone" 390x844
evidence/*.png        screenshots written by the tests
```

## What worked

- **Q1, runtime routes.** The router starts empty. An app initializer fetches `/api/metadata` and calls `Router.resetConfig()` with one route per page: `{ path: page.route, component: TEMPLATES[page.template] ?? UnknownTemplate, data: { page } }`. With `withComponentInputBinding()` the page metadata and the `:id` route parameter arrive as signal inputs (`page = input.required<PageMeta>()`, `id = input.required<string>()`). Navigation comes from metadata. A page asking for a template the renderer lacks (`OrderBoard`, `template: kanban`) shows a visible error and the rest of the app keeps working (test Q1).
- **Q2, grid.** The `@angular/cdk/table` table with column defs generated in `@for` from metadata worked first time. Sorting, paging and filtering run on the server: `httpResource()` re-fetches whenever the sort, page, size, filter or role signal changes, so no manual subscription code was needed. The filter builder only offers `userFilters` columns, with operators by type taken from the data-access set (`contains`, `startsWith`, `eq`, `ne`, `lt`, `le`, `gt`, `ge`). The stub also **rejects** a filter or sort on a column that is not allowed: it returns 400 with `errors[{field, message}]`. The client UI is a convenience, and the server enforces the rule.
- **Q3, form.** Reactive Forms are built from metadata. Type to control: string → text (`note` → textarea), int → `type=number` + integer validator, decimal → `type=text inputmode=decimal` + string-based validator, enum → select, date → `type=date` with an ISO string value, bool → checkbox, ref → a small lookup combobox against `/api/lookups/<Entity>` with value `{id, display}`. Rules: required, min, max, minLength/maxLength (the YAML's `max` on a string means length; the stub turns it into `maxLength`), and pattern (from a UI override, with a label-keyed message). An invalid form never sends a PUT (asserted). The server error `422 {errors:[{field:"number", message:"Order number SO-1002 is already used..."}]}` is placed on the `number` control with `setErrors({server})`. It clears when the user edits the field. Errors for a child collection (`lines` from the `HasAtLeastOneLine` rule) show on the Lines section. Errors with `field: null` show at form level. The `visibleWhen: {field: status, op: ne, value: Draft}` section condition is evaluated in the browser with a 20-line evaluator over the D2 operators.
- **Decimal display.** Decimals stay **strings** end to end. The stub does arithmetic in BigInt minor units. The client formats with `Intl.NumberFormat.prototype.format(string)`, which formats a decimal string exactly (ECMA-402 NumberFormat v3, available in current Chromium). Comparisons for min/max use a string comparator, so no value goes through a JS `number`. Proof: a total of `12345678901234567.89` (above 2^53) shows as `12,345,678,901,234,567.89`, and server-side sorting puts it first in descending order (test Q2, `list-default-desktop.png`).
- **Q4, actions.** The server adds `_actions: ["SubmitOrder"]` to each row and record, from the command's `transition.from` and `permissions`. The renderer shows a button only if the page lists the action **and** the record allows it. Switching the role in the shell (`X-Role` header) re-fetches the data, and the buttons disappear for Manager. The server also refuses a command that is not allowed (403), so the flag only hides the button and never grants access.
- **Q5, Tailwind coverage.** A Playwright test visits 6 pages in both projects. It collects every class on every rendered element (509 usages) and checks each against the loaded style sheets' selectors with `CSS.escape`. The only unstyled classes are the two that exist only in metadata: `bg-fuchsia-200` and `text-fuchsia-900`. These are on the element (asserted with `toHaveClass`) but have no rule (`background-color: rgba(0, 0, 0, 0)`). `bg-lime-200`, also metadata-only but safelisted with `@source inline("bg-lime-200")`, is styled. See `evidence/metadata-only-class-desktop.png`: the Total column has no background and the Status column is lime.
- **Q6, runtime branding.** `@theme` tokens compile to utilities that read `var(--token)` (for example, `.bg-primary-600{background-color:var(--color-primary-600)}` in the built CSS). Swapping a `<link href="/themes/ocean.css">` that redefines the variables in an unlayered `:root` re-brands the app at once. Unlayered rules beat Tailwind's `@layer theme`. The colours, the font (`--font-sans` → DejaVu Serif), the radius (`--radius-card`) and `color-scheme: dark` all changed. The strongest proof is in test Q6: the test **writes a new theme file into `themes/` while the app is running**. The shell lists it from `/api/themes`, selecting it changes the header to `rgb(200, 30, 90)` and the font to DejaVu Sans Mono, and the test then deletes the file. Nothing was rebuilt.
- **Q7, responsive.** The list template shows the CDK table from `md` up and the same rows as cards below it. The form is one column on a phone and two from `md`. The shell has a sidebar on desktop and a horizontally scrolling nav bar on a phone. I checked all 10 screenshots by eye (vision); they look as described.
- **ADR-0018, labels.** Every label in metadata is `{key, text}`. `SessionService.t()` looks up the key in `/api/i18n/<lang>` and falls back to the text. Switching to `de` re-labels the nav, title, filter options and command buttons, and keys without a translation show the fallback text (test).
- **ADR-0007, defaults.** `effectiveUi()` in the stub computes one list page and one form page per aggregate entity and lets UI overrides replace them page by page. `CustomerList`/`CustomerDetail` have no override at all and render fine (badge "default UI"). `DraftOrders` overrides only `query` and `actions`; its columns are the computed default (all fields).
- **ADR-0017, smoke tests.** Each template has Playwright smoke tests at two widths. The whole suite runs in about 20 s against the built app served by the stub (Playwright `webServer`), with a `POST /api/_reset` before each test.

## What didn't work / limits

- **Playwright on this WSL host needed system libraries** (`libnss3`, `libnspr4`, `libasound2t64`). `npx playwright install-deps` needs sudo, so I did not use it. Workaround without root: `apt-get download libnss3 libnspr4 libasound2t64` and `dpkg-deb -x` into `.pw-libs/root` (git-ignored). `playwright.config.ts` adds that directory to `LD_LIBRARY_PATH` if it exists. This works but is a local hack: CI should use the official Playwright Docker image or install the dependencies as root.
- **Validation messages are hard-coded English in the renderer** ("Number is required."). Only the pattern message comes from metadata as a label key. Client-side messages need keys too, which is an ADR-0018 gap.
- **The native `<input type=date>` follows the browser locale, not the app language.** The screenshots show `10/01/2026` because headless Chromium runs in en-US. The app's language switch has no way to change it; I did not screenshot this under `de`. Grid dates use `Intl` with the app language. A locale-aware date control is a template-level decision for later.
- **Classes from metadata bypass the theme.** The safelisted `bg-lime-200` cell is unreadable in the dark ocean theme: light ink on a lime background (`list-ocean-phone.png`). Even when a metadata class is styled, it is a fixed colour that ignores branding. The UI model should carry semantic hints such as `emphasis: warning`, not class names.
- **Ocean contrast:** `text-primary-700` links on a dark surface have low contrast. A theme needs semantic tokens (`--color-link`, `--color-on-surface-*`), not only a primary scale. This is token design work for the designer, not a technical blocker.
- **Not tested:** real devices, keyboard-only use of the lookup (no arrow-key navigation), accessibility audit, opacity modifiers (`bg-primary-600/50`) under runtime themes, editing child lines, Angular Signal Forms (I used stable Reactive Forms), dev-server proxying (the stub serves the production build).
- `npm audit` reports 1 high + 1 low in **dev-server** dependencies (vite 8.3.0 via `@angular/build` 22.2.4: launch-editor/vite advisories). The production bundle is not affected. The suggested fix downgrades `@angular/build` and I did not apply it.

## Surprises

1. **Tailwind v4 automatic source detection hides the Q5 failure mode and scans test files.** With a plain `@import 'tailwindcss'`, Tailwind scans every file in the project that is not git-ignored, so it found `bg-fuchsia-200` in `stub/model.mjs` and generated it (built CSS 15.44 kB vs 14.54 kB). It also read `[data-testid=action-SubmitOrder]:visible` in an e2e spec as a class candidate, and the build printed `▲ [WARNING] Unexpected "=" [css-syntax-error]`. The spike therefore uses `@import 'tailwindcss' source(none); @source "./app";` so that only the renderer templates are scanned. **The renderer must pin its sources explicitly.**
2. **The pilot's `OrderList` can never show `SubmitOrder`.** It lists `OpenOrders` (status Submitted), but `SubmitOrder` goes from Draft. The metadata is valid but the action is dead on that page. I added a `DraftOrders` page to exercise the list action. A validator rule could warn when a page action can never apply to the page's query.
3. **The pilot UI YAML says `template: detail` for a page that holds a form.** The plan's proposed template set is list, detail and form, so the difference between detail and form is not defined yet. The registry maps `detail` to the form template for now.
4. **`inject()` after `await` in `provideAppInitializer` throws NG0203.** Inject everything before the first `await`.
5. `@theme` only emits variables that some utility uses. I used `@theme static` so that every brand token exists as a variable for runtime themes to rely on. That costs nothing here.
6. npm 11.19 no longer runs dependency install scripts by default (it warned about esbuild, lmdb, @parcel/watcher and msgpackr-extract). The build still worked through the prebuilt optional platform packages.
7. The Angular CLI now scaffolds Tailwind directly (`ng new --style tailwind`), creating `.postcssrc.json` with `@tailwindcss/postcss`. No manual integration was needed.

## Built CSS and safelist

- Built CSS: **14,539 bytes raw, 3,815 bytes gzip** (CLI estimate 3.31 kB transfer), containing Tailwind preflight + used utilities + all brand tokens.
- Safelist: **none needed for the templates**, because every class they render is present (509 usages checked). The safelist is needed only for classes that arrive in metadata, and it has to be declared at build time (`@source inline("…")`), which defeats the point. Recommendation: forbid raw class names in the UI model.

## Licences and versions (Q8)

Angular **22.2.4** is the npm `latest` tag for the CLI (core 22.2.3; `next` is 22.3.0-next.3), so the plan's "22+" holds.

| Direct dependency | Version | Licence |
|---|---|---|
| @angular/core, common, compiler, forms, platform-browser, router | 22.2.3 | MIT |
| @angular/cdk | 22.2.4 | MIT |
| @angular/cli, @angular/build | 22.2.4 | MIT |
| @angular/compiler-cli | 22.2.3 | MIT |
| rxjs | 7.8.2 | Apache-2.0 |
| tslib | 2.8.1 | 0BSD |
| tailwindcss, @tailwindcss/postcss | 4.3.3 | MIT |
| postcss | 8.5.32 | MIT |
| @playwright/test | 1.64.1 | Apache-2.0 |
| typescript | 6.0.3 | Apache-2.0 |
| prettier (scaffolded) | 3.9.10 | MIT |

Whole tree (390 packages, from `package-lock.json`): 322 MIT, 13 Apache-2.0, 16 ISC, 7 BSD-2, 4 BSD-3, 1 0BSD, 1 Apache-2.0 AND BSD-3, plus **MPL-2.0 ×24** (`lightningcss` and its platform binaries, via `@tailwindcss/node` and `vite`), **CC-BY-4.0 ×1** (`caniuse-lite`, browser data), and **BlueOak-1.0.0 ×1** (`lru-cache`, via the CLI). All of these are open-source and all are **build-time only**. The shipped bundle contains only Angular, CDK, rxjs and tslib (from `dist/karu-renderer/3rdpartylicenses.txt`). MPL-2.0 is weak, file-level copyleft and applies only if lightningcss itself is modified and distributed. The CI licence gate should allow MPL-2.0 and CC-BY-4.0 for dev dependencies, or list these packages as known exceptions. Playwright's Chromium headless shell is 156.0.8078.4 (playwright build 1248).

## ADR impact

- **ADR-0008 (compiled templates, runtime CSS variables): KEEP, amend.** Both halves held: compiled templates give complete CSS with no safelist, and colours, font, radius and colour scheme change at runtime from a CSS file. Proposed additions to Consequences:
  - *"Good, because a theme is a CSS file of variable values loaded at runtime; adding or editing a theme needs no rebuild."*
  - *"Bad, because Tailwind must scan only the renderer's own sources (`@import 'tailwindcss' source(none); @source "./app";`); automatic detection would also pick up metadata, stub and test files."*
  - *"Bad, because a class name that appears only in UI metadata is not styled. The UI model therefore carries no CSS classes, only semantic hints that templates map to compiled classes."*
  - *"Themes define semantic tokens (surface, ink, muted, line, link, danger, on-primary, color-scheme), not only a primary scale, so dark themes stay readable."*
  - Wording fix: Context says "a theme change means a rebuild" for compiled templates. Proposed: *"a layout change means a rebuild; a theme (branding) change does not."*
- **ADR-0007 (default UI computed at runtime): KEEP, amend.** Computed defaults plus page-level overrides rendered fine, including a page with no UI file and a page with only `query` and `actions`. Proposed addition: *"The runtime computes the effective UI on the server; the renderer receives complete page metadata and never computes defaults itself. The same function backs the CLI command that prints the effective UI."* Open points to record: how explicit `navigation` combines with default pages (the spike appends unreferenced list pages), and validator warnings for page actions that can never apply to the page's query (the pilot's `OrderList` + `SubmitOrder`).
- **ADR-0018 (localisation-ready labels): KEEP, amend.** Key plus fallback text works and is cheap. Proposed addition: *"Every label in UI metadata is `{key, text}` with keys `<feature>.<Entity>.<field>`, `<feature>.<Entity>.<field>.<Value>` for enum values, `<feature>.pages.<Page>` and `<feature>.commands.<Command>`. Renderer-owned texts (validation messages, pager, buttons) are keyed too. Numbers and dates are formatted with the user's language through Intl."*
- **ADR-0017 (Playwright smoke test per template): KEEP, amend.** The suite (26 tests, about 20 s, two viewports) caught real problems during the spike. Proposed addition: *"Smoke tests run against the built app and a stub or test-mode runtime with a reset endpoint; CI uses an image with Playwright's system dependencies (installing them needs root)."*

None of the four ADRs needs to be superseded.

## How to reproduce

Versions: Node v24.22.1, npm 11.19.1, Angular CLI 22.2.4 / Angular 22.2.3, @angular/cdk 22.2.4, tailwindcss + @tailwindcss/postcss 4.3.3, @playwright/test 1.64.1, TypeScript 6.0.3, Ubuntu 24.04 on WSL.

```bash
cd spikes/angular-renderer
# how it was created
npx -y @angular/cli@22.2.4 new karu-renderer --directory . --style tailwind --minimal --skip-git \
  --routing --ssr=false --zoneless --ai-config none --package-manager npm --interactive=false
npm install @angular/cdk@22.2.4
npm install -D @playwright/test@1.64.1
npx playwright install chromium

# only if Chromium reports missing libnss3/libnspr4/libasound2 and you have no sudo:
mkdir -p .pw-libs/debs && cd .pw-libs/debs && apt-get download libnss3 libnspr4 libasound2t64 \
  && for d in *.deb; do dpkg-deb -x "$d" ../root; done && cd ../..

npm install          # on a fresh clone
npm run build        # -> dist/karu-renderer/browser
npx playwright test  # starts node stub/server.mjs on :4300; screenshots -> evidence/
npm run stub         # manual run: http://localhost:4300 (serves the build + API)
```

Evidence (all written by the tests and checked by eye):
`list-default-{desktop,phone}.png`, `list-ocean-{desktop,phone}.png`, `form-default-{desktop,phone}.png`, `form-ocean-{desktop,phone}.png`, `form-server-error-{desktop,phone}.png`, `metadata-only-class-desktop.png`.
