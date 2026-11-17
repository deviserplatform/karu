# Tasks: add-backoffice-shell

## Dependency overview

```text
wave 1:  1 Tailwind, tokens, component layer and source guards
         2 Icon schema, UI structures, metadata and SVG renderer
         3 Manifest theme selection, safe reader and line validator
wave 2:  4 Runtime theme endpoint and dev proxy (after 3)
         5 Shell, mode bootstrap/picker and old-shell test adaptations (after 1, 2)
wave 3:  6 Lists, reports, filters, views and parameters (after 1, 5)
         7 Shared field controls and lookup (after 1, 5)
         8 Form, detail and child-grid templates (after 1, 5)
         9 Record actions, dialogs and progress (after 1, 5)
         10 Approval templates and decisions (after 1, 5)
         11 Notifications, sign-in and unknown-template page (after 1, 5)
wave 4:  12 Sample themes/icons, sample tests and ADR amendment (after 2, 3, 4, 5, 6–11)
wave 5:  13 Real-browser theme edit/reload proof (after 12)
wave 6:  14 Integration only (after 13)
```

Groups in one wave own disjoint files and tests. The template groups split by whole template file; none edits global styles, shared metadata types, fixture helpers or existing e2e tests. Group 1 owns global classes and guard scripts; group 2 owns MetamodelBuilder.cs; group 3 owns ModelLoader.cs and Codes.cs; group 4 owns RuntimeHost.cs and proxy.conf.json; group 5 alone owns app.ts, index.html and existing e2e adaptations. Later sample-only assertions may be added by group 12 to files owned by earlier waves, never in parallel. Group 9 edits action-dialogs.ts only after group 1's single token-backdrop bridge is merged.

Shared rules for every group:
- Read AGENTS.md, proposal.md, design.md and the delta specs before starting. Do not edit openspec/. Commit as `add-backoffice-shell: group <n>` only during the later delegated apply workflow.
- No new NuGet/npm package. Only group 1 edits package.json: two Tailwind versions to `~4.3.0` and the explicitly approved build script. Keep other direct dependency declarations/resolutions stable where unrelated; do not run a broad npm update. Keep source(none), @source "./app", schemaVersion 1 and the draft-07 subset. Only icon on UI groups and theme on the manifest become legal keywords.
- Preserve every existing data-testid, route, view query, permission, API request and feature assertion. Existing test edits are only the user-approved replaced-shell/header/navigation adaptations; no skips or weakened checks. Never keep fake hidden links to appease old tests.
- Backend gate B, exact command from repository root:
  `export PATH=$HOME/.dotnet:$PATH && : "${KARU_TEST_POSTGRES:?Set KARU_TEST_POSTGRES to the dev PostgreSQL connection string}" && dotnet build Karu.slnx && dotnet test Karu.slnx`.
  Start the dev `karu-postgres` container first using src/Karu.Runtime/README.md. An example local setup is `podman start karu-postgres` and `export KARU_TEST_POSTGRES='Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu'` (dev container only). Every group must leave B green, not only its targeted tests. PostgreSQL cases must run, not skip; inspect the test report. In CI/tests that do not supply the environment variable, preserve existing explicit skip behaviour, but that is not a completed apply gate.
- Frontend gate F, exact command from repository root:
  `(cd web && npm ci && npm run build && npx playwright test)`.
  Every renderer group (1, 2, 5–13) runs F; group 4 also runs F after wave merge because it changes theme routing/proxy behaviour. Group 3 has no renderer changes. Parent runs B and F after each merged wave. Only one Playwright runner/fixed-port dev server and one PostgreSQL-mutating backend suite may run at once; coordinate delegated workers instead of racing the shared resources. Focused commands below are in addition to the applicable gates.
- Give npm ci, dotnet test, Playwright and merges a 600 s budget. On this host run long gates as tracked background jobs with logs rather than allowing the shorter foreground tool limit to kill them; record exit codes and summary output. Never report pass from a partial log.
- Sample stays unchanged until group 12. Foundation tests use code-built models or group-owned fixtures/temporary copies. Never edit migrations/model-snapshot.json or generate a migration for presentation-only changes.
- Global classes are defined by group 1. If a missing semantic selector blocks a template group, report it to the parent for a small serialized foundation amendment; do not create duplicate local styling or edit another concurrent group's files. Keep all class constants/host/conditional bindings in each template's migration scope.
- Source migration is incremental: guard unit tests and palette guard run from wave 1; each template group runs check-component-classes with its --files set. The unrestricted full-source semantic check must pass after wave 3. No package script exception permits adding a new npm test script.
- Existing files below have been located; names marked new are planned additions. If discovery shows an additional affected file, report the exact dependency before extending ownership. Every group is intended for one Sonnet session of at most 150 turns; stop and request a split rather than expanding indefinitely.

## 1. Tailwind upgrade, tokens and global component layer

Dependencies: none.

Files:
- web/package.json, web/package-lock.json, web/src/styles.css.
- New web/scripts/check-template-colours.mjs, check-template-colours.test.mjs, check-component-classes.mjs, check-component-classes.test.mjs; optional fixture inputs only under web/scripts/fixtures/component-classes/ (new).
- web/src/app/templates/action-dialogs.ts: only replace raw backdrop colour with the new token utility for the interim green build; group 9 owns its final semantic migration.
- New web/e2e/component-layer.spec.ts and web/e2e/contrast-helpers.ts. Own default token/class contrast and stylesheet assertions; fixture DOM may exercise compiled classes without adding production routes.
- web/README.md: component vocabulary, palette check/build wiring and incremental migration commands.

Test: `(cd web && npm ci && node --test scripts/check-template-colours.test.mjs scripts/check-component-classes.test.mjs && node scripts/check-template-colours.mjs && npm run build && npx playwright test e2e/component-layer.spec.ts)`, then B and F.

- [x] 1.1 Confirm both requested Tailwind packages resolve in 4.3, update only the authorised package.json fields and lockfile as D1. Verify npm ls tailwindcss @tailwindcss/postcss, build success and the exact package.json diff (no other fields).
- [x] 1.2 Inventory every existing template/host/class helper, define D2's full shared component vocabulary and light/dark tokens with correct cascade, color-scheme and custom dark variant. Verify the component-contract fixture tests, compiled required selectors, existing token names and static emissions; component-layer.spec.ts checks shared controls, intent buttons/badges, table/dialog and shell-class specimens in both modes.
- [x] 1.3 Build the dependency-free palette guard and fixture tests covering standard palette families, variant chains, black/white, opacity forms, arbitrary literal colours, inline colour styles, conditional/host/constants, component-local @apply and accepted semantic/layout classes. Wire it before ng build; fix the single existing raw backdrop via dialog-backdrop. Verify negative fixtures fail with file:line before Angular compilation and clean app sources pass.
- [x] 1.4 Add source-contract checker with scoped --files and full-tree modes, rejecting remaining presentation utilities/local @apply/undefined semantic classes and checking minimum single global definitions. Unit-test against isolated positive/negative fixtures; do not claim current unmigrated files pass the full semantic check. Verify default computed text contrast and visible focus pair matrix using the helper in both modes; document exact commands and the direct-ng-build bypass.

## 2. Icon keyword, schema, UI structures, metadata and renderer

Dependencies: none. Own all icon contracts so group 5 can consume them without editing these files.

Files:
- schemas/ui.schema.json (navigation group icon only).
- src/Karu.Metamodel/Ui/UiOverrides.cs, src/Karu.Model/MetamodelBuilder.cs.
- src/Karu.Ui/UiMetadata.cs, src/Karu.Ui/EffectiveUi.cs.
- web/src/app/core/metadata.ts (optional NavGroup.icon), new web/src/app/icons.ts.
- New tests/Karu.Model.Tests/NavigationIconTests.cs and group-owned fixtures under fixtures/ui-group-icon-*/; new tests/Karu.Ui.Tests/NavigationIconUiTests.cs; new tests/Karu.Cli.Tests/NavigationIconCommandTests.cs; new tests/Karu.Metamodel.Tests/NavigationIconTypeTests.cs.
- New web/scripts/icon-coverage.test.mjs: schema-to-table coverage and safe primitive/attribute/fallback source checks. Browser rendering of the icon component is owned by group 5, where the shell first imports it; do not invent a production test route in group 2. Existing tests/Karu.Model.Tests/SchemaKeywordTests.cs and SchemaDefinitionsTests.cs are run, not changed unless the explicit icon addition requires an allowed-key assertion fix; no schema count change.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Model.Tests --filter 'FullyQualifiedName~NavigationIcon|FullyQualifiedName~SchemaKeyword|FullyQualifiedName~SchemaDefinitions|FullyQualifiedName~UiLoading' && dotnet test tests/Karu.Ui.Tests --filter FullyQualifiedName~NavigationIcon && dotnet test tests/Karu.Cli.Tests --filter FullyQualifiedName~NavigationIcon && dotnet test tests/Karu.Metamodel.Tests --filter 'FullyQualifiedName~NavigationIcon|FullyQualifiedName~LayerBoundary' && (cd web && npm ci && node --test scripts/icon-coverage.test.mjs && npm run build)`, then B and F. Browser icon rendering is verified in group 5, not against a component absent from the old shell.

- [x] 2.1 Add exactly D6's 16-name string enum. Verify all names load, a missing icon stays valid, unknown name gets KARU204 at the exact UI file:line/column with permitted values, wrong type fails, and item-level icon/CSS/future hints remain refused. Recheck fixtures that pin allowed-key lists; do not make unrelated keys legal.
- [x] 2.2 Add optional init-only icon properties preserving constructors, builder resolution and JSON omission. Verify code-built old constructors, no application UI references, filtered group icon retention, empty-group removal and default/platform icon omission. On fixture models prove karu ui/runtime metadata parity including icons.
- [x] 2.3 Copy SVG primitives into the one fixed renderer file with upstream revision, ISC notice and applicable upstream attributions; no package/runtime fetch/dynamic HTML. Verify schema enum and SVG table coverage, nonempty safe primitive definitions, currentColor/aria-hidden and fixed fallback logic in source-contract tests. Group 5 verifies every glyph's actual rendering and label-based naming through the shell. Add public API comments documenting omission/fallback in owned types.

## 3. Model theme selection, safe reads and line validation

Dependencies: none. No MetamodelBuilder/AppModel change; selection lives on LoadedModel as D7.

Files:
- schemas/manifest.schema.json; src/Karu.Model/ModelLoader.cs; src/Karu.Model/Diagnostics/Codes.cs.
- New src/Karu.Model/Themes/ThemeFile.cs, ThemeFiles.cs (safe selection/read helper), ThemeFileKind.cs (approved native regular-file checks), ThemeCss.cs (line grammar).
- New tests/Karu.Model.Tests/ThemeSelectionTests.cs, ThemeCssTests.cs, ThemePathTests.cs; new fixtures under tests/Karu.Model.Tests/fixtures/theme-*/.
- New tests/Karu.Cli.Tests/ThemeValidateCommandTests.cs (fixture/temporary models, not sample).
- New docs/design/model-theme-format.md: exact grammar, values, positioned diagnostics and safe-path policy. Runtime linking/serving docs belong to group 4.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Model.Tests --filter 'FullyQualifiedName~Theme|FullyQualifiedName~SchemaKeyword|FullyQualifiedName~YamlTree|FullyQualifiedName~ModelLoader' && dotnet test tests/Karu.Cli.Tests --filter FullyQualifiedName~ThemeValidate`, then B.

- [x] 3.1 Add only optional manifest theme slug, retain version 1, and store selection/resource outside the application metamodel. Verify omitted theme compatibility, malformed/empty/non-string/path-traversal refusals and exactly one version error before any theme I/O for unsupported version.
- [x] 3.2 Implement shared safe read/selection checks and KARU607/608 with D8 message/position contracts. Verify missing/unreadable files, escaping paths and file/directory symlinks (including later replacement), no read of malformed selectors, relative file paths, and no diagnostic absolute paths or exception internals. As approved during apply, retain the inclusive 256 KiB raw-byte cap and reject non-regular Unix files as unreadable before a potentially blocking read; prove FIFO refusal/replacement with a bounded self-cleaning probe, exact size boundary, and empty/read-only regular-file compatibility. Fail closed as unreadable when native type detection is unavailable, and distinguish executed platform tests from source review.
- [x] 3.3 Implement line-state grammar covering both selectors, multiple/repeated blocks, last-wins declarations, blank/comments/BOM/LF/CRLF, font/colour/var/calc values and all D8 unsafe forms. Verify offending lines/columns, unclosed comment/block origin, inline/nested rules and declaration/escape/URL injection refusals, no ordinary color-scheme property and no partial successful build.
- [x] 3.4 Integrate into ModelLoader so CLI validate exits 1 on theme errors and existing rules still run consistently. Verify exact CLI diagnostic/exit assertions, no-theme unchanged fixtures and no stray theme warning. Document only the supported line format and startup-vs-reload selection boundary; run schema subset tests without adding a schema file.

## 4. Runtime theme serving and development proxy

Dependencies: after group 3. Runs beside group 5 with disjoint ownership; index.html belongs exclusively to group 5.

Files:
- New src/Karu.Runtime/ThemeEndpoints.cs; src/Karu.Runtime/RuntimeHost.cs.
- web/proxy.conf.json (exact /theme.css proxy in addition to existing /api).
- New tests/Karu.Runtime.Tests/ThemeEndpointTests.cs, ThemeStartupTests.cs and group-owned fixture folder fixtures/theme-shell/ (or temporary copy of a valid runtime fixture).
- src/Karu.Runtime/README.md: endpoint headers/status, grammar reference, cache/reload semantics, fail-closed log behaviour, manifest restart boundary and unauthenticated stylesheet availability.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Runtime.Tests --filter 'FullyQualifiedName~ThemeEndpoint|FullyQualifiedName~ThemeStartup'`, then B; after merge with group 5 run F and verify ng serve proxies /theme.css to the same runtime target.

- [x] 4.1 Map GET /theme.css unconditionally ahead of effective static/fallback handling, outside API authentication. Verify no-web-root, signed-out dev/provider, selected/no theme, exact MIME/no-store/nosniff, conflicting web-root theme.css and SPA fallback cases, with no changes to API/session/notification behaviours.
- [x] 4.2 Re-read and validate every request before response bytes. Verify valid edits with the same runtime instance, missing/deleted/unreadable/linked/unsafe replacement returning 422 empty CSS and safe positioned logs, no stale old CSS, and ordinary metadata/data requests remaining healthy. Verify initially invalid CSS stops startup with exit 2.
- [x] 4.3 Add the dev proxy path and endpoint documentation. Verify configuration parses, the documented valid/invalid examples through shared reader tests, and the focused runtime suite plus both merged gates. Do not add a public/theme.css placeholder or theme name to metadata.

## 5. Shell, first-paint mode and existing test adaptations

Dependencies: after groups 1 and 2. Consumes group 4 endpoint once wave 2 merges; mocks an empty theme response in focused tests when needed. Owns all existing e2e shell-navigation changes.

Files:
- web/src/app/app.ts; new web/src/app/core/shell.ts and core/theme.ts; optional new web/src/app/theme-picker.ts if extracted (keep the picker in app.ts otherwise). No edit to core/session.ts or core/notifications.ts unless a concrete integration defect is reported and approved as an ownership divergence.
- web/src/index.html: early inline mode script AND /theme.css link after injected renderer CSS in production document order.
- New web/e2e/shell.spec.ts, mode.spec.ts, icons.spec.ts, navigation-helpers.ts; web/e2e/fixtures.ts only for mock group icons/mode/empty-theme responses. icons.spec.ts renders every allowed icon through the actual shell/component, plus missing/unknown fallback and accessible labels.
- Existing web/e2e/smoke.spec.ts, session.spec.ts, views.spec.ts, my-approvals.spec.ts, notifications.spec.ts, reports.spec.ts, oidc.spec.ts, provider-sign-in.spec.ts: only old-shell/header/navigation-dependent helpers/assertions. If another existing test is found to depend on the replaced shell, inventory the exact line and report before extending this list. Group 12 may later add sample-icon/theme assertions in smoke.spec.ts.
- web/README.md: shell/mode/collapse keys, keyboard behaviour and selector compatibility.

Test: `(cd web && npm ci && node scripts/check-component-classes.mjs --files src/app/app.ts src/app/core/shell.ts src/app/core/theme.ts && npm run build && npx playwright test e2e/shell.spec.ts e2e/mode.spec.ts e2e/icons.spec.ts e2e/session.spec.ts e2e/views.spec.ts e2e/my-approvals.spec.ts e2e/notifications.spec.ts e2e/oidc.spec.ts e2e/provider-sign-in.spec.ts e2e/smoke.spec.ts e2e/reports.spec.ts)`, then B and F. If theme-picker.ts is extracted, include it in the scoped source check.

- [x] 5.1 Replace old header/nav with activity bar, selected-group sidebar, title row and status-bar footer using D2 classes. Preserve every existing data-testid and shortCommit, add D4's new handles, keep platform notifications and user controls at the bottom, and show roles. Verify group order, title, footer tooltip/dirty suffix, same routes, empty/no metadata, sign-in/error/no-session cases and provider/dev controls.
- [x] 5.2 Implement route/group/view matching, toggle/collapse persistence and mobile overlay transitions as D4. Verify selected/different icon behaviour, collapse button, persisted desktop reload, invalid/throwing storage, deep detail/create links, exact view matching, phone initially closed, close on navigation/Escape/backdrop, re-open on later navigation and resize preserving desktop preference. Verify role/user change discards inaccessible groups.
- [x] 5.3 Implement keyboard/focus/inert behaviour from D5, labelled nav landmarks and icon aria-pressed/expanded/controls. Verify Tab/Shift+Tab containment on phone, Enter/Space activation, visible token focus, Escape restoration, heading focus after navigation and no desktop focus trap. Menus retain dev switching/sign-out assertions; bell count/refresh checks remain unchanged except location.
- [x] 5.4 Implement light/dark/system service and picker with guarded storage and the inline first-paint script. Verify OS default and live system change, explicit override/reload, returning to system, bad stored mode, throwing reads/writes and first paint with Angular bundles delayed. Verify mode selection available on sign-in/error states and token/native color-scheme agreement.
- [x] 5.5 Add model stylesheet link after compiled CSS, verify actual production DOM order and computed override precedence with mocked safe CSS in both modes. Adapt old-shell-dependent tests via the new navigation helper, without weakening feature/permission/request assertions; compare data-testid inventory before/after. Document behaviour and pass F in both viewport projects.

## 6. List, report, filters, views and parameters onto component classes

Dependencies: after groups 1 and 5. No global stylesheet or existing e2e edits.

Files: web/src/app/templates/list-template.ts, report-template.ts, filter-bar.ts, view-picker.ts, param-form.ts. New web/e2e/list-components.spec.ts only if focused new styling assertions are needed; use existing contrast helper without editing it.

Test: `(cd web && npm ci && node scripts/check-component-classes.mjs --files src/app/templates/list-template.ts src/app/templates/report-template.ts src/app/templates/filter-bar.ts src/app/templates/view-picker.ts src/app/templates/param-form.ts && npm run build && npx playwright test e2e/renderer.spec.ts e2e/filters.spec.ts e2e/views.spec.ts e2e/params.spec.ts e2e/param-ranges.spec.ts e2e/report.spec.ts e2e/reports.spec.ts)`, then B and F (browser runs serialized).

- [x] 6.1 Migrate list/report cards, grid/headers/cells, links, headings, empty/error/loading/truncation/pager states and action toolbars to D2 classes, layout only left in markup. Verify scoped source check, both responsive representations, exact decimal/ref formatting, sorting/paging and report read-only behaviour in the named existing tests.
- [x] 6.2 Migrate filter, view and parameter controls, constant/conditional class strings and lookup input-class forwarding; neutral/current/error states use component variants. Verify exact filter/view/parameter requests, server field errors, required-parameter wait, numeric/datetime boundaries and phone navigation helper behaviour remain green. Retain existing inline comments/API comments, update only styling terminology where relevant.

## 7. Shared fields and lookup onto component classes

Dependencies: after groups 1 and 5. Can run beside groups 6 and 8; keep public control/inputClass APIs backward-compatible so not-yet-migrated consumers work.

Files: web/src/app/templates/form-fields.ts, lookup.ts. New web/e2e/control-components.spec.ts only for new control style/focus assertions.

Test: `(cd web && npm ci && node scripts/check-component-classes.mjs --files src/app/templates/form-fields.ts src/app/templates/lookup.ts && npm run build && npx playwright test e2e/renderer.spec.ts e2e/detail.spec.ts e2e/value-fields.spec.ts e2e/child-grids.spec.ts e2e/field-conditions.spec.ts e2e/params.spec.ts)`, then B and F (serialized).

- [x] 7.1 Replace labels, errors, inputs/selects/checkbox/value groups and lookup popup/option styling, including host and inputClass defaults, with shared classes. Verify scoped source checker, required/invalid/read-only/disabled states, field associations and lookup keyboard behaviour in both modes, without changing values, validators, emits or control names.
- [x] 7.2 Verify all named existing tests, including exact lookup id/display requests, server value-part errors, requiredWhen changes and readonly metadata. Add focused component assertions only in the new test file; document inputClass compatibility in owned public comments rather than editing other groups' consumers.

## 8. Form, detail and child-grid templates onto component classes

Dependencies: after groups 1 and 5. Shares no files with group 7; existing shared-control APIs remain stable.

Files: web/src/app/templates/form-template.ts, detail-template.ts, child-grid.ts. New web/e2e/form-components.spec.ts only if needed for feature-specific presentation checks.

Test: `(cd web && npm ci && node scripts/check-component-classes.mjs --files src/app/templates/form-template.ts src/app/templates/detail-template.ts src/app/templates/child-grid.ts && npm run build && npx playwright test e2e/detail.spec.ts e2e/readonly.spec.ts e2e/value-fields.spec.ts e2e/child-grids.spec.ts e2e/field-conditions.spec.ts e2e/conditions.spec.ts)`, then B and F (serialized).

- [x] 8.1 Move headings, sections/cards, field/panel errors, save/cancel/back controls and related-record layout presentation onto semantic classes. Verify source check and named form/detail/readonly tests; preserve page-title and every form data-testid, public inputs, request bodies and navigation.
- [x] 8.2 Migrate editable/read-only child tables and phone cards, add/remove buttons, column labels/errors and numeric presentation. Verify root-plus-children payloads, new/kept/deleted rows, errors by indexed path, blocked collections and read-only field omissions remain exactly as before. Update owned explanatory comments only where styling vocabulary changes.

## 9. Record actions, dialogs and state progress onto component classes

Dependencies: after groups 1 and 5; group 1's action-dialogs.ts bridge must be present first.

Files: web/src/app/templates/record-actions.ts, action-dialogs.ts, state-progress.ts. New web/e2e/action-components.spec.ts only if needed.

Test: `(cd web && npm ci && node scripts/check-component-classes.mjs --files src/app/templates/record-actions.ts src/app/templates/action-dialogs.ts src/app/templates/state-progress.ts && npm run build && npx playwright test e2e/actions.spec.ts e2e/events.spec.ts e2e/readonly.spec.ts e2e/conditions.spec.ts)`, then B and F (serialized).

- [x] 9.1 Replace dynamic intent button strings, disabled/hidden states and state badges/progress styling with base+semantic modifier classes, including neutral-to-secondary mapping. Verify primary/neutral/danger intents, current/done/unreached state readability and unchanged state/role availability using existing tests and scoped check.
- [x] 9.2 Migrate native dialogs, confirmation/input fields, footer/errors/backdrop onto the shared dialog/control/toolbar classes; remove the interim token utility from markup. Verify keyboard focus, Escape/cancel no-write, confirm/delete, parameter input errors and command success/failure reload behaviour at both widths. Retain native dialog interaction and data-testids; no component @apply.

## 10. Approvals templates onto component classes

Dependencies: after groups 1 and 5. Does not edit shared dialogs/actions or existing tests.

Files: web/src/app/templates/my-approvals.ts, record-approvals.ts, approval-decision.ts. New web/e2e/approval-components.spec.ts only for needed focused presentation checks.

Test: `(cd web && npm ci && node scripts/check-component-classes.mjs --files src/app/templates/my-approvals.ts src/app/templates/record-approvals.ts src/app/templates/approval-decision.ts && npm run build && npx playwright test e2e/my-approvals.spec.ts e2e/record-approvals.spec.ts e2e/approval-dialog.spec.ts)`, then B and F (serialized).

- [x] 10.1 Migrate approvals list tables/cards, record links, status badges, timestamps, paging, headings/loading/empty/errors and decision controls to shared classes, preserving every testid and server label. Verify scoped checker and pending/empty/unknown-definition/no-metadata cases in both modes and viewports.
- [x] 10.2 Migrate decision dialog/control presentation without changing comment limits, bodies or reload events. Verify only-own-assignment controls, approve/reject/cancel, 409/server errors and list/record refresh assertions remain unchanged. Document semantic status mapping in owned helper comments.

## 11. Notifications, sign-in and unknown-template presentation

Dependencies: after groups 1 and 5. No shell/core service edits.

Files: web/src/app/templates/my-notifications.ts, sign-in.ts, unknown-template.ts. New web/e2e/platform-components.spec.ts only if needed.

Test: `(cd web && npm ci && node scripts/check-component-classes.mjs --files src/app/templates/my-notifications.ts src/app/templates/sign-in.ts src/app/templates/unknown-template.ts && npm run build && npx playwright test e2e/notifications.spec.ts e2e/session.spec.ts e2e/provider-sign-in.spec.ts e2e/renderer.spec.ts)`, then B and F (serialized).

- [x] 11.1 Migrate notification table/cards, unread marker, mark controls, error/empty/loading/pager and links to semantic classes. Verify scoped checker and message-as-plain-text, read/all/read-link behaviour, bell updates and error preservation; no polling or notification service changes.
- [x] 11.2 Migrate dev/provider sign-in and unknown-template errors to shared controls/cards/alerts/headings. Verify dev selection, provider returnUrl/failure handling, no-session fallback and per-page unknown-template isolation unchanged in both modes. Preserve all data-testids and owned comments describing behaviour.

## 12. Sample rollout, sample assertions and documentation amendment

Dependencies: after groups 2–11, with wave 3 full-source checker green. No template restyling work deferred to this group.

Files:
- samples/backoffice/app.yaml, features/catalogue/catalogue.ui.yaml; new features/customers/customers.ui.yaml and themes/backoffice/theme.css.
- tests/Karu.Model.Tests/PilotModelTests.cs (single-UI-feature assumption and sample icon assertions); tests/Karu.Runtime.Tests/SampleUiTests.cs (sample icon/group/CLI parity assertions and obsolete no-customers-UI comment); new tests/Karu.Runtime.Tests/SampleThemeTests.cs and tests/Karu.Cli.Tests/SampleThemeCommandTests.cs.
- tests/Karu.Cli.Tests/SampleCustomers.cs only for an actual theme/UI copy gap during restoration; tests/Karu.Cli.Tests/CliTests.cs sample UI assertions if affected. Existing copies using recursive CopyDir should already carry the theme. Inspect each named path before changing it, no speculative helper rewrite.
- web/e2e/smoke.spec.ts: add sample-specific icon/theme assertions only, no feature assertion weakening; new web/e2e/sample-theme.spec.ts using group 1 contrast helpers for actual sample/default computed surfaces.
- docs/adr/0008-template-delivery.md More Information; docs/design/pilot-model/README.md icon/theme build-status notes. No Phase 5/MVP-close claim.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet run --project src/Karu.Cli -- validate samples/backoffice && dotnet run --project src/Karu.Cli -- ui samples/backoffice --user manager.dev && dotnet test tests/Karu.Model.Tests --filter FullyQualifiedName~PilotModel && dotnet test tests/Karu.Runtime.Tests --filter 'FullyQualifiedName~SampleUi|FullyQualifiedName~SampleTheme' && dotnet test tests/Karu.Cli.Tests --filter 'FullyQualifiedName~SampleTheme|FullyQualifiedName~CliTests' && (cd web && npm ci && node scripts/check-component-classes.mjs && npm run build && npx playwright test e2e/sample-theme.spec.ts e2e/smoke.spec.ts)`, then B and F.

- [x] 12.1 Select backoffice theme, add package/users icons without changing existing item order or routes, and use navigation-only customers UI so pages stay computed. Verify validate exits 0 without warnings, catalogue has seven items, Customers/Approvals retain position, generated Approvals uses fallback, Warehouse filtering/start route remain correct and metadata/karu ui icons match.
- [x] 12.2 Supply both-mode primary overrides and verify actual sample/default computed contrast matrix and production stylesheet precedence. Run a migration no-change check on a temporary sample copy using `dotnet run --project src/Karu.Cli -- migrations add <temporary-copy> check-no-change`; verify it reports no changes and writes no migration/snapshot bytes. Do not run a potentially writing diagnostic on the tracked sample.
- [x] 12.3 Fix the known PilotModelTests single-UI-feature assertion, add sample endpoint/CLI tests, and check sample-copy/removal helpers for the newly selected theme and customers UI file. Run B including CLI rewind/golden migration tests and generator consumers; change only demonstrably broken sample assumptions. Re-run existing smoke assertions with group 5 helpers, no fresh broad navigation rewrite.
- [x] 12.4 Amend ADR-0008 More Information and pilot-model icon/theme notes to match the implemented shell, component layer, first-paint mode and reload-only branding. Verify every claimed command/format against tests, preserve ADR history/decision and do not mark later Phase 5 stages complete.

## 13. Real-browser theme edit and reload proof

Dependencies: after group 12. This is separate from sample rollout to bound runtime/process harness work.

Files: new web/e2e/theme-reload.spec.ts and web/e2e/theme-runtime.ts; web/README.md add the isolated reload-test command and cleanup notes (serial after groups 1/5). No tracked sample writes and no edits to shared serve.sh or shared smoke runtime.

Test: `(cd web && npm ci && npm run build && npx playwright test e2e/theme-reload.spec.ts)`, then B and F.

- [x] 13.1 Build an isolated per-test sample-copy/runtime harness with current compiled .NET/renderer output, fresh SQLite migrations, a free loopback port and bounded readiness/exit waits; use TMPDIR and clean process/files in finally. Verify independent desktop/phone runs do not mutate tracked sample, shared smoke DB or each other's CSS and failures do not orphan runtime processes.
- [x] 13.2 With the browser signed in, measure primary colour, edit valid light and dark CSS values in that copy, reload and measure new colours using the same runtime PID and renderer artifact hashes. Verify both override modes win without a rebuild/restart; inject forbidden CSS and verify 422 empty stylesheet plus usable default-theme page. Record actual outputs and cleanup in the group report and document the command.

## 14. Integration

Dependencies: after groups 13 and 15. No implementation files allocated; report findings before adding a follow-up fix group. The user approved group 15 after the real-browser review found lost focus on dialog dismissal.

Test: `openspec validate add-backoffice-shell --strict`, B, `(cd web && node --test scripts/check-template-colours.test.mjs scripts/check-component-classes.test.mjs scripts/icon-coverage.test.mjs && node scripts/check-template-colours.mjs && node scripts/check-component-classes.mjs)`, then F.

- [x] 14.1 Run the exact integration commands on the merged branch and report exit codes/test totals. Confirm PostgreSQL cases ran with KARU_TEST_POSTGRES and no new skip, all Playwright projects passed, every app template/host/constant is migrated, required global classes exist once and no component-local @apply or raw palette remains.
- [x] 14.2 Review package/lockfile diff for only the approved Tailwind/build changes and necessary Tailwind transitive resolutions, JSON Schema diffs for only built keywords, layer boundaries and complete old data-testid inventory. Verify every schema enum has a bundled SVG and retained licence attribution. Use git diff and source-check outputs, not visual assumptions.
- [x] 14.3 On SQLite and PostgreSQL sample runtime, inspect every page in light/dark at desktop/phone widths (lists/reports, create/detail, filters/views, lookup/value/child fields, actions/dialogs/progress, approvals, notifications, sign-in/error). Record keyboard navigation, focus restoration, first-paint behaviour, collapse/storage failure and commit/roles status bar. Match the contrast checks to actual rendered states; report any visual/accessibility issue rather than weakening thresholds.
- [x] 14.4 Confirm the real-browser same-PID/same-build reload proof and manifest-restart boundary, safe failure after an invalid CSS edit, CLI file:line errors for unknown icon/invalid theme, and no database migration change. Report remaining limitations from design Risks/Open Questions; do not claim arbitrary custom themes have automated contrast validation.

## 15. Approved integration follow-up: shared dialog focus restoration

Dependencies: after group 13, before final acceptance of group 14. Approved by the user after the supplemental review reproduced focus falling to BODY on Escape in all eight provider/mode/viewport combinations.

Files: web/src/app/templates/action-dialogs.ts (shared Modal lifecycle only); new web/e2e/dialog-focus.spec.ts. No packages, request changes, testid changes, or caller-specific workarounds.

Test: `(cd web && npm run build && npx playwright test e2e/dialog-focus.spec.ts e2e/actions.spec.ts e2e/approval-dialog.spec.ts)`, then fresh B/F and the real SQLite/PostgreSQL integration review for group 14.

- [x] 15.1 Repair the shared native-dialog lifecycle so Escape/Cancel restores a connected, enabled, non-inert invoking control for confirmation, command-input and approval dialogs. Preserve native modal behavior, busy handling and cancel/no-write semantics; tolerate removed invokers and avoid stealing meaningful focus elsewhere.
- [x] 15.2 Add red/green browser regressions for Escape and Cancel across shared callers and both viewport projects, including repeated reopening and unavailable invokers. Keep the original real-runtime review assertion; rerun and record the complete integration gates and visual review before acceptance.
