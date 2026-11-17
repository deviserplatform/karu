---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# Layout templates as compiled Angular components; colours and typography as runtime CSS variables

## Context and Problem Statement

The UI model is semantic; themes and page templates decide layout, breakpoints and look. Templates can be Angular components compiled into the renderer or loaded at runtime. Tailwind generates CSS only for class names it finds at build time.

## Decision Drivers

* No new template DSL
* Tailwind must see class names at build time
* Branding should change without a rebuild
* Angular compiles templates ahead of time

## Considered Options

* Layout templates as compiled Angular components; colours and typography as runtime CSS variables
* Templates loaded at runtime

## Decision Outcome

Chosen option: "Compiled Angular components plus runtime CSS variables". Compiled templates fit both Angular AOT and Tailwind's build-time CSS. Tailwind v4 exposes theme tokens as CSS variables, so branding can change without a rebuild.

### Consequences

* Good, because no template format, runtime compilation or class safelist needed
* Good, because branding (colours, typography) changes at runtime
* Bad, because a layout change means a rebuild, acceptable because layouts change far less often than models; a theme (branding) change does not
* Good, because a theme is a CSS file of variable values loaded at runtime; adding or editing a theme needs no rebuild
* Bad, because Tailwind must scan only the renderer's own sources (`@import 'tailwindcss' source(none); @source "./app";`); automatic detection would also pick up metadata, stub and test files
* Bad, because a class name that appears only in UI metadata is not styled; the UI model therefore carries no CSS classes, only semantic hints that templates map to compiled classes
* Good, because themes define semantic tokens (surface, ink, muted, line, link, danger, on-primary, color-scheme), not only a primary scale, so dark themes stay readable

## Pros and Cons of the Options

### Layout templates as compiled Angular components; colours and typography as runtime CSS variables

* Good, because it fits AOT and Tailwind
* Bad, because layout changes need a rebuild

### Templates loaded at runtime

* Good, because layouts change without a rebuild
* Bad, because it needs a template format (a new DSL), runtime compilation and a theme build step or class safelist

## More Information

* Source: design plan decision D8, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 0.
* Tailwind v4 CSS variables: https://stevekinney.com/courses/tailwind/colors-and-css-variables
* Phase 0 spike: one list and one form drawn from metadata, with a Tailwind theme build.
* Amended 2026-10-29 with the Phase 0 spike findings: [spikes/angular-renderer/FINDINGS.md](../../spikes/angular-renderer/FINDINGS.md).
* Implemented by `add-backoffice-shell`: a renderer-owned activity bar, collapsible navigation panel, title and commit/roles status bars; shared semantic component classes live in the global Tailwind component layer. UI metadata contains navigation icon names and semantic hints, never CSS classes or layout tokens.
* Light/dark/system is a browser preference. A synchronous script selects the first-paint mode before Angular and hands that choice to the application; the renderer owns `color-scheme`. A model theme overrides allowlisted colour/font/radius variables with unlayered `:root` and `[data-theme="dark"]` blocks, not the `color-scheme` property itself. The prior Consequences section records the original design vocabulary, not a CSS grammar extension.
* `app.yaml` selects `theme: backoffice` and `themes/backoffice/theme.css` supplies branding. The runtime validates and serves only that selection at public `/theme.css` with `Cache-Control: no-store`; CSS edits take effect on browser reload without rebuilding or restarting, while a manifest selection change needs a runtime restart. Invalid CSS edits return 422 with an empty stylesheet so renderer defaults remain usable. See [model-theme-format.md](../design/model-theme-format.md) and the renderer/runtime READMEs for the restricted grammar, diagnostics and commands.
* `samples/backoffice` demonstrates teal primary colours in both modes, `package`/`users` navigation icons and computed Customers pages despite its navigation-only UI file. Its committed theme/default contrast is browser-tested; arbitrary user-authored theme contrast is not automatically validated. These amendments do not close the remaining Phase 5/MVP work.
