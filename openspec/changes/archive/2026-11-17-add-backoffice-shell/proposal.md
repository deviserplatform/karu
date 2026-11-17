# Proposal: add-backoffice-shell

## Why

Phase 5.1 makes the sample fit for back-office use: the current header and all-groups navigation consume space, templates repeat presentation utilities, and the renderer has neither a mode preference nor model-selected branding. ADR-0008 already requires compiled layouts and runtime CSS-variable themes; this change supplies that presentation boundary without adding logic or CSS classes to YAML.

## What Changes

- Raise only the existing `tailwindcss` and `@tailwindcss/postcss` dependencies to `~4.3.0`, updating their lockfile resolution without upgrading unrelated direct dependencies. The only other permitted `package.json` edit is the user-approved build script wiring for the palette guard before `ng build`. Preflight `npm view tailwindcss@4.3 version` succeeded and returned releases 4.3.0 through 4.3.5. Preserve `source(none)` and `@source "./app"`. No new npm or NuGet package.
- Define the global semantic component layer once using token utilities and `@apply`: buttons and intent variants, controls, field labels/errors, cards, badges by intent, tables, dialogs, errors, toolbars, navigation, activity buttons, panels and status bar. Migrate every renderer template and class-producing helper; markup retains layout utilities only. A plain Node palette guard rejects raw palette colours with file:line diagnostics; component styles must not use `@apply`.
- Preserve existing token names, extend them for the shell and interaction/status states, and supply light tokens in `@theme static` and dark overrides on `html[data-theme="dark"]`, including `color-scheme`. Add the specified `dark` custom variant. Default to the OS preference; persist light/dark/system choice, apply it before first paint, and follow OS changes only in system mode. Default and sample themes must meet WCAG AA text contrast in both modes.
- Replace the blue header and top navigation with a narrow metadata-driven activity bar, selected-group sidebar, title row and bottom status bar. Platform controls remain at the bottom of the activity bar: notification bell/count, mode picker, user menu with unchanged dev switching and sign-out semantics. Preserve every existing `data-testid`, including `footer-commit`; show roles in the status bar. Persist panel collapse, use an overlay below `md`, and provide keyboard, focus and labelled-navigation support.
- Add only `icon` on UI navigation groups and `theme` on the manifest to the JSON Schemas (ADR-0011 draft-07 subset). The optional icon is one of 16 fixed Lucide names, validated at load and carried through overrides, effective metadata and `karu ui`; omission renders the label's first letter. Copy SVG data with its ISC notice into one renderer file, without an icon dependency; test schema-to-renderer coverage.
- `theme: <name>` selects `themes/<name>/theme.css`. Validate its safe line-oriented custom-property-only format, with errors at file:line; serve `/theme.css` after renderer CSS, including an empty response without a theme. Re-read and revalidate the selected file on requests so valid edits need only a browser reload, never a rebuild or runtime restart. Do not expose arbitrary model paths or serve invalid replacement CSS.
- Sample: icons on existing backoffice groups, unchanged navigation order/items, and `themes/backoffice/theme.css` overriding the primary colours in both modes. Add focused Playwright coverage and amend ADR-0008 More Information with the shell, component layer and mode/theme boundary. The user approved adapting existing tests only where they depend on the replaced shell/header/navigation (including opening the selected group/mobile panel); preserve every feature assertion and data-testid, with no skips or weakened permissions/data checks.

## Capabilities

Approved during integration: repair the shared native-dialog focus lifecycle so Escape/Cancel returns focus to a still-available invoking control for command, confirmation and approval dialogs. Add regressions without changing requests, permissions or cancel/no-write semantics; rerun integration after this bounded follow-up.

### New Capabilities

- `model-themes`: manifest-selected CSS-variable themes, restricted syntax and positioned validation, runtime serving and reload behaviour.

### Modified Capabilities

- `web-renderer`: semantic component classes, palette enforcement, light/dark/system mode, activity/sidebar/status shell, icon rendering and preserved renderer behaviour.
- `ui-overrides`: optional validated icon keyword on navigation groups, without CSS classes or unrelated future hints.
- `ui-metadata`: group icons in effective metadata and CLI output, preserving labels, visibility, views, order and start-route rules.
- `metamodel`: optional group icon in separate UI override structures, never in the application metamodel.
- `model-loading`: optional manifest theme and selected stylesheet loading/validation without changing schema version 1.
- `model-traceability`: existing commit footer moves to the status bar with its value and tooltip unchanged.

## Impact

Relies on ADR-0007 (server-computed effective UI), ADR-0008 (compiled templates, semantic tokens and runtime branding), ADR-0016 (additive version-1 format), ADR-0024 (semantic hints and view-aware navigation), and ADR-0011 (schema subset and positioned diagnostics). Planning follows Phase 5 stage 5.1 and the newest archived change, `2026-11-16-add-sql-queries`.

Models touched: UI (`navigation[].icon`), manifest (`theme`), and renderer presentation. No application-model or infrastructure-model keyword; a manifest branding selection is kept outside the application metamodel. No database migration, new extension contract, CSS/template DSL, live YAML reload, arbitrary CSS, custom UI components, per-view icons, UI parameters, placement or visibleWhen.

Affected areas: `schemas/manifest.schema.json`, `schemas/ui.schema.json`, model loading/rules and UI override types, effective UI/metadata, runtime theme endpoint, every template under `web/src/app`, global stylesheet and index bootstrap, Node scripts and e2e tests, sample theme and UI files, web/runtime documentation and ADR-0008. Exact ownership, commands and integration gates are in tasks.md.
