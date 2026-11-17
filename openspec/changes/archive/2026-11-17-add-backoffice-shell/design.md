# Design: add-backoffice-shell

## Context

See proposal.md for motivation and scope. This is Phase 5 stage 5.1, not an implementation of the later scenario-test or governance stages. Read AGENTS.md, openspec/config.yaml, the design plan, the phase-5 shell sketch, ADR-0007/0008/0011/0016/0024 and archived add-sql-queries before applying.

Observed seams:
- `web/src/app/app.ts` owns the header, user menu, notification bell, all navigation groups and footer. Its exact view-aware route matching must survive. `app.config.ts` loads session then metadata and installs the routes. `core/session.ts` keeps dev/provider switching and sign-out behaviour; do not rewrite authentication.
- `web/src/styles.css` has `@theme static`, semantic primary/surface/ink/muted/line/link/danger tokens, Ubuntu Sans and radius-card. There is no component layer or dark override. Source scanning is already correctly explicit. Templates include presentation strings both inline and in constants (`param-form`, `record-actions`, `view-picker`, `state-progress`, `action-dialogs`). The latter has the one raw palette occurrence found: `backdrop:bg-black/40`.
- `web/package.json` uses `build: ng build`, Tailwind dependencies `^4.1.12`, and no Node test script. `web/.postcssrc.json` supplies the existing plugin. `npm view tailwindcss@4.3 version` succeeded with 4.3.0–4.3.5; there is no version blocker.
- Icons travel through `NavGroupDef` in `src/Karu.Metamodel/Ui/UiOverrides.cs`, `BuildFeatureUi` in `MetamodelBuilder.cs`, `UiNavGroup` in `Karu.Ui/UiMetadata.cs` and `EffectiveUi.cs`. The schema currently permits group label/items only. JSON omits nulls. Keep absent-icon metadata unchanged.
- The manifest schema permits schemaVersion/name/label/features/roles only. `ModelLoader` retains positioned YAML plus raw SQL resources; CLI validate uses that loader. `RuntimeHost` already has the loaded model before building and maps endpoints before optional static files and SPA fallback.
- `spikes/angular-renderer/FINDINGS.md` proves runtime token overrides without rebuilding, but reports poor dark link contrast. Port the principle, not its stub services, untested accessibility or old palette.
- Existing smoke tests assume all groups' links are visible at once. `my-approvals.spec.ts` clicks another group's link directly; phone view tests click navigation again after navigation. The replacement shell requires adapting these interactions, not merely retaining selectors.

## Goals / Non-Goals

Goals: a compiled, accessible renderer shell; one global presentation vocabulary; two readable modes with persistent preference; optional semantic group icons; safe runtime CSS variables selected by the manifest. All prior feature/API semantics, navigation ordering and view query semantics remain.

Non-goals: a CSS parser, arbitrary theme CSS, user-authored layouts, live manifest/UI-model reload, new npm/NuGet packages, database/schema changes, application-model presentation references, changes to auth or notification polling, or deferred UI keywords. No YAML logic: algorithms stay in platform C#/TypeScript, never configuration. This presentation change needs no new C# extension contract.

## Decisions

### D1. Approved constraint clarifications

The user approved both narrow exceptions after reviewing their impacts:
1. `package.json` may change the two Tailwind version strings and only the build script: `node scripts/check-template-colours.mjs && ng build`. No other script, dependency or package metadata edits. `npm run build` is the supported guarded command; a direct `npx ng build` bypasses this preflight and is not the acceptance gate. Separate guard commands are available for development. Rejected: a separate optional guard that CI/users can forget, or a local PostCSS plugin that runs during rather than before ng build.
2. Existing tests may change only their dependency on the replaced shell/header/navigation: open the appropriate activity group/panel and reopen after mobile navigation; replace simultaneous all-group visibility with per-group assertions. Preserve feature assertions, permission checks, request expectations and every existing data-testid. No skips, deletion of coverage or fake hidden links to satisfy old tests. Rejected: retaining the old all-group navigation or weakening the tests.

These decisions are settled; do not re-request approval during apply. They do not authorize implementation in the propose workflow.

### D2. Shared tokens, cascade and component contract

Keep every existing token name: primary-50/100/500/600/700, on-primary, surface, canvas, ink, muted, line, link, danger, danger-soft, font-sans and radius-card. Add colour tokens for sidebar, activity, on-activity, hover, focus, success/success-soft/on-success, warning/warning-soft/on-warning, on-danger, dialog-backdrop and any genuinely necessary interaction pair. Every colour token has both light and dark values. Non-colour font/radius/spacing tokens may be shared.

Light values stay in `@theme static`. Put `html[data-theme="dark"]` overrides inside `@layer theme`, not in unlayered CSS: model themes are unlayered and must beat both defaults despite selector specificity. Set light/dark color-scheme on html with the respective mode. Preserve exactly:
- `@import 'tailwindcss' source(none);`
- `@source "./app";`
- `@custom-variant dark (&:where([data-theme=dark], [data-theme=dark] *));`

Prefer mode-dependent semantic tokens to dark: classes. Model CSS overrides variables, not selectors/layout. Primary scale names remain for compatibility but may have mode-specific values; never assume primary-700 means a readable dark-mode foreground.

Define once in `web/src/styles.css`, under `@layer components`, using `@apply` of primitive token-backed utilities, not `@apply` of another custom component class:

| Classes | Contract |
| --- | --- |
| btn; btn-primary, btn-secondary, btn-danger, btn-ghost, btn-icon | Base plus modifiers composed in markup; disabled and token focus states in the layer. Map neutral intent to secondary. |
| input, select, field-label, field-error | Shared native controls, required/error and disabled states; lookup consumes the same input class. |
| card; badge plus badge-primary, badge-neutral, badge-danger, badge-success, badge-warning | Surfaces and semantic intent/status pairs; map existing statuses explicitly without changing their meaning. |
| data-table | Descendant th/td/row styling; preserve sorting controls, numeric alignment, CDK structure and phone cards. |
| dialog, alert-error, toolbar | Native dialogs/backdrop and shared errors/actions; backdrop uses dialog-backdrop token. |
| nav-item, nav-item-active, activity-item, panel, status-bar | Shared shell states; routerLinkActive becomes nav-item-active. |
| renderer-shell, title-row, page-heading, text-subtle, text-label, text-link, numeric-value, empty-state, progress-step/current/done, lookup-options/option, menu/menu-item | Additional renderer-owned semantic presentation; define upfront so later template groups do not edit global CSS. |

This minimum is an API between task groups; foundation work must inventory all templates and include any additional shared selector needed. Pure layout utilities remain in templates: display, flex/grid, alignment, spacing, sizes, positioning, overflow, responsive layout and sr-only. Colours, borders/radii, typography, shadows, opacity/disabled appearance and interactive presentation move into semantic classes. Numeric/text formatting and typography become semantic selectors; class-producing constants and host bindings are included. No local @apply; no component layer duplicated per template; no new CSS in YAML/metadata.

The palette guard scans `.ts`, `.html` and component `.css` under `web/src/app`, including constants/conditional strings/host and class bindings, for built-in palette families, black/white, prefixed/variant/opacity forms and arbitrary literal colours or inline colour styles. It must not mistake primary/neutral semantic component names for built-in palette utilities. Reject component-local @apply too. Use Node stdlib and fixtures in script tests, not a new parser package. The guard enforces raw colours; a separate source-contract test/review enforces layout-only markup, required class definitions and global-only @apply. Test negative cases from an isolated temporary source tree, not by corrupting production source.

Because the guard starts in group 1, that group changes the action-dialogs raw backdrop to `backdrop:bg-dialog-backdrop` as a temporary token-utility bridge. Group 9 later moves the whole dialog to semantic classes. Intermediate waves may contain old semantic utility strings; final completion may not. Rejected: deferring enforcement until the end or broad safelisting.

### D3. First paint and mode state

Use localStorage key `karu.theme`, with only `light`, `dark`, `system`. An early, small synchronous inline script in index.html head reads it in try/catch, defaults invalid/unavailable values to system, resolves matchMedia, then sets `document.documentElement.dataset.theme` to light/dark and `style.colorScheme` consistently. It runs before CSS/application script processing and uses no API, module load or Angular dependency.

`web/src/app/core/theme.ts` owns the interactive state, same key/resolution rules, safe persistence and matchMedia listener. Explicit selection works in memory when writing storage fails; system responds to OS changes; explicit modes ignore them. Dispose listeners with service lifetime. Use a compact accessible three-choice picker, reachable from a bottom activity button, rather than a two-state toggle that cannot select system. Initialise it from the bootstrap result to avoid a boot-time flash or divergent UI. Keep mode picker usable on sign-in/error pages too. Rejected: Angular-only initialisation (too late) and storing only the resolved mode (loses system preference).

### D4. Activity/sidebar state and routes

Keep shell composition in app.ts with a focused `core/shell.ts` helper for selection, collapse and responsive panel state; do not change page route generation. Use stable metadata group `label.key`, not display text or array index, as selection identity. One button per remaining server-filtered group, in order. `data-testid=nav-group` stays on one label-bearing element per activity group (visually hidden labels are fine). `data-testid=nav` stays on the page navigation, only present after metadata has loaded. Preserve all existing app-title/user-control/user-menu/user-menu-list/user-name/user-roles/switch-*/sign-out/notification-bell/notification-count/load-error/footer-commit identifiers.

New test handles: activity-bar, activity-group (with data-group-key), sidebar-panel, sidebar-collapse, sidebar-backdrop, theme-toggle, theme-options, theme-light/theme-dark/theme-system, status-roles, shell-page-title. Do not duplicate old page-title: templates retain their existing page heading/testid; title row uses shell-page-title. Both show the server page title, not a label inferred from the URL.

State transitions:
- At boot select the route's group when it can be resolved; detail/create routes map back to their entity list navigation. Otherwise first group. Matching the exact view query beats the unfiltered item; route prefix/subset matching must keep a product detail under Products, without Products also current on Draft products. Reuse current IsActiveMatchOptions and handle route parameters through router metadata, not substring guesses.
- Clicking a different group selects it and opens its panel, without navigating until an item is chosen. Clicking the selected icon toggles open/collapsed. `aria-pressed` is selection; `aria-expanded` is whether its controlled panel is visible.
- Persist desktop collapse boolean as `karu.sidebar.collapsed`, with try/catch and invalid value fallback to open. Selecting another group opens and persists open on desktop. Selection itself need not persist: route is authoritative on reload. On external route changes select the matching group, but do not silently undo persisted desktop collapse.
- Below md (48rem, default 768 CSS px), activity stays; overlay starts closed regardless of desktop preference. Mobile overlay open/close is transient and never writes the desktop preference. Selecting an item closes it even when the route is already current. Escape/backdrop/collapse closes it. On desktop/mobile breakpoint crossing, close transient overlay and restore the desktop preference as appropriate. Storage failure leaves in-memory controls working.
- Dev switching/reloaded metadata re-resolves the active group; remove stale group selections and old links. An unlisted routable page or Notifications may have no matching group: retain a still-visible selected group, else first; show the actual page title, not that group's title.

Do not keep hidden inactive links merely so old global nav assertions pass. The active group's link list alone is in the sidebar. Sidebar is a labelled nav inside its panel, distinct from the Activity nav. Retain footer as a slim status bar, with shortCommit unchanged and roles joined consistently. Use app-label + page-title in title row. Bottom activity controls retain notification visibility/count/polling and session semantics; keyboard focus and announcements must not depend on emoji.

### D5. Keyboard and overlay behaviour

Use native buttons/links, aria-controls pointing to sidebar-panel, accessible names from metadata labels and visible token-based focus rings. Tab reaches each group and bottom control; Enter/Space activates group buttons. A sidebar collapse button has an explicit name. Selected group and current page are different announced states.

On mobile, the panel is a modal overlay containing its labelled nav: use existing Angular CDK focus support or native dialog semantics without adding a package. Move focus into it, contain Tab/Shift+Tab, make background content inert while leaving the activity bar visibly present (it is inert while the modal is open), close on Escape/backdrop and return focus to the invoking activity button. Navigation closes the overlay and focuses the new page heading. Closing a nested user/theme menu must not accidentally dispatch another shell action. Desktop panel is not modal and does not trap focus. Keep reduced-motion preferences; no animation required.

Rejected: nonmodal floating links over focusable content, hidden test-only navigation, and raw SVG HTML from metadata.

Decided during integration, with user approval: the shared native-dialog directive must retain its invoking control and close/restore focus when Angular removes the dialog after Escape or Cancel. This applies to command input, confirmation and approval callers, without changing cancellation or request behavior. Restore only a connected, enabled, non-inert invoker; do not steal focus from another meaningful control or fail if the invoker was removed. Group 15 owns this narrow lifecycle follow-up before group 14 is accepted.

### D6. Icons: schema to compiled SVG

Add only `navigation.items.properties.icon` in schemas/ui.schema.json (the array items object denotes a group), a string enum of exactly these 16 names:
`boxes`, `package`, `users`, `contact`, `shopping-cart`, `receipt`, `chart-no-axes-combined`, `clipboard-check`, `calendar-days`, `warehouse`, `truck`, `settings`, `file-text`, `folder-open`, `circle-help`, `layout-dashboard`.

The schema enum gives existing KARU204 positioned invalid-value diagnostics; no new icon diagnostic. Keep draft-07 subset and existing schema definitions in sync without adding future keys. Scan negative fixtures for icon/theme placeholders; none were found by the initial icon/theme search, but recheck allowed-key message expectations after adding the manifest key.

Add optional init-only `Icon` to NavGroupDef and UiNavGroup, preserving positional constructors and absent/null output. BuildFeatureUi copies it; EffectiveUi carries it through permission-filtered declared groups. Default groups and generated Approvals retain no icon and use first-letter fallback. No hardcoded brand icons for generated groups in this change. Existing metadata envelope unchanged; no theme name in app metadata. `karu ui` follows the same producer and needs no separate semantic logic.

`web/src/app/icons.ts` is the single compiled SVG renderer/data table for the enum and platform controls. Copy the named SVG primitives from Lucide, retain the upstream licence notice and required attribution (including any additional upstream attribution applicable to chosen glyphs), and record upstream revision/provenance. The official lucide-icons/lucide LICENSE was checked during planning: alongside ISC it retains MIT attribution for Feather-derived icons, including moon and common chevrons. Preserve that applicable notice too; do not label copied platform glyphs ISC-only. No fetched SVGs at runtime, npm package, dynamic HTML or sanitizer bypass. Render a fixed set of primitive elements/attributes with currentColor, viewBox and decorative aria-hidden; button carries the name. Missing/mismatched icon falls back to the first Unicode character of label.text, with a safe placeholder for empty metadata. Renderer tests compare schema enum names to the actual table and render every entry. Rejected: an npm icon dependency, arbitrary URL/path icons, and CSS classes in the UI model.

### D7. Manifest theme selection and layer boundary

Add only optional `theme` string, pattern `^[a-z][a-z0-9-]*$`, to schemas/manifest.schema.json. Version stays 1. Do not add to schemas/app.schema.json: app.yaml is the manifest, not an application feature file.

Keep selection/resource data on LoadedModel as a new optional `Theme` resource (new file `src/Karu.Model/Themes/ThemeFile.cs`), containing selected name, relative path, text and manifest source position. RuntimeHost already has LoadedModel: it can pass root/selection to serving directly. No Theme property on AppModel, no UI reference from the application metamodel, no builder change for theme carriage, no metadata theme property. This keeps icon and theme foundations disjoint and preserves layer tests. CLI validate and startup both call ModelLoader, so both get identical validation. Theme files never enter migration snapshots. Rejected: placing CSS/path data on AppModel or caching theme bytes in role metadata.

Read after version/schema checks, only when theme is a valid slug; do not touch the filesystem for malformed selections or unsupported schema versions. Unselected folders are ignored (not a theme discovery endpoint). The safe reader is shared by startup and request-time refresh. Resolve paths under the model root, verify containment with OS-appropriate comparison, and reject symbolic links/reparse points anywhere below the model root on the themes/name/theme.css chain. Recheck every read. Reject symlinks even if currently internal rather than supporting link-resolution races. This is a local model-file trust boundary, not a defence against an adversary concurrently replacing filesystem directories between syscalls; document that limitation rather than promising a filesystem sandbox.

Decided during apply, with user approval: retain a 256 KiB inclusive limit on raw stylesheet bytes. A larger file is KARU607 `unreadable`, with no partial or stale stylesheet served. Require a regular stylesheet file; reject Unix FIFOs, sockets and devices as KARU607 `unreadable` before a potentially blocking read. Use verified platform-specific checks where portable file attributes cannot establish the file type, without adding a package. Recheck replacement on every read, test FIFO refusal with a bounded probe that cleans up its process/files, and preserve valid empty/read-only regular files. This hardening does not remove the concurrent-hostile-filesystem limitation above.

Also decided during apply, with user approval: fail closed when the platform cannot establish the stylesheet's file type. Linux uses `statx`; macOS uses `getattrlist`; Windows retains its file-attribute checks. An unavailable or blocked native entry point, failed type query or unsupported Unix platform yields KARU607 `unreadable` even for a regular file. Do not fall back to opening an unclassified path. Linux behavior was executed during apply; macOS was source-reviewed but not executed on a Mac, and Windows was not executed on this host. These remain platform-verification limitations, not claims of passing cross-platform runs.

### D8. Line-oriented theme grammar and diagnostics

Implement `Themes/ThemeCss.cs` as a deterministic per-line state machine reused at load and request time, with no CSS-parser package. UTF-8 text, CRLF/LF accepted, optional leading BOM. Empty file is valid and equivalent to no overrides. Multiple allowed blocks and repeated custom properties are legal, last declaration wins in CSS order. The supported formatting is intentionally narrow:
- Blank lines allowed. CSS block comments may occupy their own lines and span lines; no trailing code on comment boundary lines, nested comments or inline comments.
- Outside a block a trimmed line must be exactly `:root {` or `[data-theme="dark"] {` (allow insignificant spaces before `{`). A selector and declarations cannot share a line; no selector lists or single-quoted selector alias.
- Inside a block a trimmed line is `}` or one complete `--name: value;` declaration. Custom property names match `--[A-Za-z_][A-Za-z0-9_-]*`. One declaration per line; no multiline value.
- Value nonempty, with balanced parentheses and quotes on that line. Permit literals used by tokens: hex/identifiers/numbers, units, font-family strings/lists, and functions rgb/rgba/hsl/hsla/oklab/oklch/lab/lch/color/color-mix/var/calc/min/max/clamp. Function names case-insensitive. Values use a conservative character set (ASCII letters/digits, whitespace, underscore, hyphen, dot, comma, #, %, +, slash, parentheses and matched single/double quotes).
- Reject backslashes (CSS escape bypasses), at signs, angle brackets, braces, interior semicolons, colon in values, !important, control characters and unlisted functions, including url/expression/image-set. These checks apply before accepting a value, including inside quoted strings. No imports, external resources, ordinary color-scheme property, @theme/@media/@layer, nested rules or selector injection. color-scheme is renderer-owned; themes override only variables.
- Unterminated block/comment uses its opening line; malformed declaration uses that line and first offending column. Preserve original line numbers while scanning comments. Collect recoverable errors; avoid cascades after an incomplete construct.

Reserve codes in Codes.cs:
| Code | Meaning and message contract |
| --- | --- |
| KARU607 | Theme resource/path failure. `theme '<name>': cannot read themes/<name>/theme.css (<reason>)`; reason is one of missing, unreadable, symbolic links are not allowed, path is outside model. At app.yaml theme value for startup/load; request log retains the same manifest position. Do not leak absolute host paths or exception internals. |
| KARU608 | Invalid CSS line. `theme CSS: <reason>; only custom-property declarations inside :root and [data-theme="dark"] blocks are allowed`; at relative stylesheet file/line/column. Reasons pinned by tests: selector is not allowed, property must be a custom property, expected one declaration ending in ';', value is not allowed, block is not closed, comment is not closed, unexpected closing brace. |

Schema type/pattern/unknown-key errors continue using existing schema diagnostics; no KARU607 cascade for an already invalid manifest theme. Existence/path checks and content validation belong to the shared theme reader called by ModelLoader, not separate CLI-only validation. New theme syntax tests run without a database. Rejected: regex-only matching of whole files, silently dropping invalid lines, or accepting arbitrary custom-property values that can fetch URLs when consumed.

### D9. Runtime endpoint, precedence and reload

New `src/Karu.Runtime/ThemeEndpoints.cs` receives root and the loaded selection and handles exactly GET /theme.css. Map it unconditionally (even without webRoot), outside authenticated API operations and role metadata caching. Ensure it short-circuits static-file handling and SPA fallback, including a conflicting file in webRoot. No query/path argument chooses a different theme. Headers: Content-Type text/css; charset=utf-8, Cache-Control no-store, X-Content-Type-Options nosniff. Return 200 empty without selection; 200 current validated bytes with selection. No conditional stale response or persistent byte cache.

Re-read selected file and validate using D8 before writing any bytes; request-time missing/unreadable/unsafe/invalid answers 422 with an empty CSS body, logs safe positioned diagnostics and leaves other endpoints running. Never serve stale last-known-good or invalid bytes. Without theme CSS, renderer defaults remain usable. Initial invalid file still prevents startup through normal model-error exit 2. No new JSON API error shape. Changing app.yaml theme selection requires normal model restart; only edits to already selected CSS are reload-only.

Link ordering must be verified against the production build, not inferred from index source: Angular inserts compiled CSS into the head. Put the model `<link rel="stylesheet" href="/theme.css">` at the beginning of body before app-root, after injected head stylesheet links in document order. The early mode script remains in head. Check actual link order and computed colours in Playwright; do not rebuild during the edit/reload test. Add /theme.css to web/proxy.conf.json with the existing runtime target so ng serve has the same behaviour. No physical public/theme.css placeholder; runtime supplies the empty response.

### D10. Contrast and source-contract verification

Use existing Playwright and Node only. Browser tests read computed colours (resolving OKLCH via browser canvas/computed rendering as necessary) and calculate relative luminance/contrast for actual foreground and backing surfaces. Include ink/muted/link on surface/canvas/sidebar/activity/hover, primary text/background, danger/success/warning badges, field errors, menu/nav active states and status bar, default and sample themes, both modes. Do not just test token presence or compare screenshots. 4.5:1 normal text, 3:1 large text; focus indicators at least 3:1 against adjoining colours where measured. Exempt genuinely disabled controls from text contrast assertions, not muted readable content. Model authors remain responsible for contrast of other custom themes; karu validate enforces syntax/safety, not arbitrary theme contrast.

The source-contract test covers every current component/host/template constant and any external templates/styles added later, required class names, single global definitions, no raw palettes and no local @apply. Foundation owns these tests and all extra semantic selectors; template groups consume the contract without concurrent stylesheet edits. `scripts/check-component-classes.mjs --files <file>...` checks one migrated ownership set during transition; without --files it checks every app source. Script unit tests use fixtures, so creating the checker does not falsely assert unmigrated templates are already clean. The full-repository check is required after wave 3 and at final integration. The build always runs the palette guard from group 1 onward.

### D11. Group ownership and green-wave sequencing

Tasks.md is authoritative. Wave 1 groups 1 (Tailwind/tokens/classes/guard), 2 (icon schema/metadata/SVG), 3 (theme manifest/reader/validator) have disjoint code/test files. Group 2 alone edits MetamodelBuilder.cs; group 3 keeps theme on LoadedModel and alone edits ModelLoader/Codes. Group 1 owns global styles, package files, scripts and the one interim action-dialogs backdrop fix.

Wave 2 groups 4 (runtime themes) and 5 (shell/mode) own disjoint files. Group 4 owns RuntimeHost/runtime README/proxy/index theme link; group 5 needs index.html for early bootstrap, so both cannot own index.html in parallel: group 4 DOES NOT edit index.html; group 5 adds both the bootstrap and theme link and tests stylesheet order. Group 4 tests the endpoint; group 5 consumes it after group 4 is merged, or uses a mock until the wave merges. Group 5 owns all existing e2e test edits for old-shell assumptions and a new navigation helper; no template-restyling group edits those existing tests.

Wave 3 groups 6–11 migrate disjoint template sets, no globals or shared fixture edits. One browser runner at a time: each group has its exact focused command, but delegated parallel workers must schedule browser runs serially; the parent runs one frontend gate after merging each wave. Backend gates also run serially on the shared PostgreSQL test database. Independent source/compile checks may run in worktrees; no simultaneous fixed-port Playwright servers or PostgreSQL mutation suites.

Wave 4 group 12 is sample rollout plus feature-specific sample tests/docs, not a substitute for earlier tests. It adds a customers.ui.yaml with navigation only; default pages stay computed. Update PilotModelTests' old Assert.Single(build.Ui.Features) and sample copy helpers that copy/remove customers files (especially SampleCustomers.cs) so rewound migration fixtures still work. No sample change before this wave. Group 13 in wave 5 separately owns the isolated real-browser theme edit/reload proof and its process harness, to keep the sample group within one session.

Wave 6 group 14 is integration only. Groups are bounded to one Sonnet session (150 turns); if a template set exposes an unplanned shared component, report the divergence before enlarging its ownership. No docs-only group and no collecting all tests at the end.

### D12. Sample and documentation

Set sample manifest theme backoffice. Catalogue group icon package; add navigation-only customers UI group with users, item Customer, same effective label/order/routes. Platform Approvals has no YAML group, so first-letter fallback remains; do not invent a configuration override for it. Sample theme overrides primary-50/100/500/600/700 and on-primary as needed in both blocks to stay readable; changes no layout. Choose coherent contrasting values, then verify computed pairs rather than freezing unmeasured colours in this proposal.

Amend ADR-0008 More Information to record the implemented shell, global component layer, mode/bootstrap/cascade and constrained model theme endpoint. Preserve its decision, history and original external reference. Update web README with class vocabulary, palette guard command, mode/panel persistence keys and guarded-build limitation; runtime README with grammar, diagnostics, caching/reload boundary and path restrictions. Group 12 updates pilot-model README's icon/theme status only; do not claim Phase 5/MVP gate is complete.

Real-browser reload proof: a new theme-reload.spec.ts creates its own temporary copy of the sample (under TMPDIR), migrates SQLite with existing CLI binaries, starts an isolated runtime on a free loopback port serving the already built renderer, signs in and reads computed primary colour. It edits only that temporary CSS, reloads the same browser/runtime, checks new light and dark overrides and then an invalid replacement/default fallback. Use a per-test process/model folder to avoid collisions between viewport workers; stop child process and remove temp files in finally. Never mutate the tracked sample or shared smoke database. No rebuild/restart between measurements. Existing serve.sh remains the baseline harness.

## Risks / Trade-offs

- Token cascades defeat dark theme overrides → put built-in dark variables in layer theme and assert production stylesheet order plus computed mode values.
- Semantic migration misses conditional/host classes → source inventory, explicit class contract and full template sweep; guard alone is not proof of migration.
- Storage fails or mode/bootstrap diverges → catch reads/writes, test bad data and throwing storage with Angular delayed.
- Overlay strands focus or makes pages unreachable → keyboard/focus/inert tests at phone and desktop, deep links and role refreshes.
- Restricted line syntax surprises designers → document exact supported formatting and positioned refusals, including custom-property-only restriction on color-scheme.
- Theme values can be syntactically safe yet unreadable → default/sample contrast gates, explicit custom-theme author responsibility.
- Theme disk read per request adds small I/O → intentional for reload-only edits; no watcher/cache complexity.
- File changes between path checks and open → reject linked components and recheck, but concurrent hostile local filesystem mutation is not a security sandbox guarantee.
- Existing sample-copy tests omit themes/new UI file → sample rollout owns fixture-copy/removal adaptations and runs the complete backend gate before reporting done.

## Migration Plan

1. Apply dependency/token/icon/theme foundations without changing the sample. Preserve old constructors and omitted optional metadata.
2. Deploy runtime serving plus compiled shell/mode/link and old-shell test adaptations; absent themes serve empty CSS and icons fall back safely.
3. Move every template onto the component vocabulary; no API/data/schema migration.
4. Select the sample theme and add icons. Verify validate, karu ui parity, migration no-change, browser reload proof and both gates.
5. Rollback branding by removing theme from app.yaml and restarting the runtime, or restore the selected theme CSS and reload for a value-only rollback. Rollback shell/layout by reverting renderer commits and rebuilding; saved mode/collapse keys may remain harmless. Do not rewrite migrations.

## Open Questions

No blocking scope or contract questions remain after D1 approval. Review choices, not unresolved implementation dependencies:
- The concrete 16-icon vocabulary and first-letter fallback for generated/default groups are proposed in D6; expand later only with matching schema/SVG tests.
- Final sample/default colour values require measured contrast and visual review during groups 1 and 12; the threshold and token contract are settled.
- The intentionally narrow CSS formatting and 422 empty-body fail-closed response are documented in D8/D9; arbitrary CSS/URLs and live manifest selection are excluded.
