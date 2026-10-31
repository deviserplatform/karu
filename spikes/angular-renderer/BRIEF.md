# Spike: angular-renderer

## Goal

Prove that one Angular app can draw a list page and a form page purely from metadata JSON,
using layout templates compiled as Angular components and a Tailwind v4 theme whose colours
and typography change at runtime through CSS variables, with no rebuild.

## ADRs tested

- ADR-0008 Compiled layout templates, runtime CSS variables for branding (primary)
- ADR-0007 Default UI computed at runtime, UI YAML holds overrides only (secondary: the
  renderer must cope with metadata that is mostly defaults)
- ADR-0018 Localisation-ready labels (secondary: labels arrive as keys plus fallback text)
- ADR-0017 Playwright smoke test per template (secondary)

## Questions to answer

1. Can routes and navigation be built at runtime from a page list in metadata, with each page
   picking a compiled template component (list, form) by name?
2. Can the list template render a grid from metadata (columns, sort, paging, user filters on
   allowed columns only) using an open-source grid (Angular CDK table preferred; AG Grid
   Community only if CDK falls short), with data from a stub endpoint?
3. Can the form template map field types to controls (string, int, decimal, enum, date, bool,
   reference lookup) and run field rules from metadata (required, min, max, length, pattern)
   in the browser, and show a server-side field error returned by the stub?
4. Do command buttons show or hide according to metadata flags (allowed by state and role)?
5. Tailwind: with templates compiled, does every class the UI needs exist in the built CSS?
   Show the failure mode too: a class name that appears only in metadata JSON is not styled.
6. Branding: can a second theme (colours, font) be applied at runtime by swapping CSS
   variable values from a JSON or CSS file, with no rebuild, and do Tailwind utilities pick it up?
7. Responsive: does one template give a usable layout at a phone width and a desktop width?
8. Which Angular version is current (the plan says 22+), and are there any licence issues in
   the dependency tree (CDK, Tailwind, Playwright)?

## Scope

In: an Angular app created with the Angular CLI; two templates (list, form); a shell with
navigation; metadata and data served as static JSON or by a tiny stub server inside the spike,
shaped for the pilot slice (Orders list with OpenOrders query; Order form with header fields
and a lines grid); two theme files; Playwright smoke tests with screenshots at two widths and
two themes.

Out: the .NET backend, auth, a real metadata API, the final metadata contract, custom
components.

## Setup and allowed dependencies

This brief allows, inside this spike only: the Angular CLI and the packages it scaffolds,
@angular/cdk, tailwindcss v4 and its Angular/PostCSS integration, @playwright/test. Verify
licences (MIT/Apache expected). Install with npm into the spike folder only; no global
installs. Node 24 and npm 11 are available.

## Done means

- `npm run build` succeeds; `npm test` or `npx playwright test` runs the smoke tests green.
- Screenshots saved under spikes/angular-renderer/evidence/: list and form, phone and desktop
  width, default and second theme (at least 4 images), plus one showing the unstyled
  metadata-only class.
- The built CSS size and the class-safelist situation are recorded.
- FINDINGS.md written (format below).

## Time box

4 hours of wall-clock work. At the box, stop building and write FINDINGS.md with what exists.

## Rules

- Work only inside spikes/angular-renderer/. Add a local .gitignore for node_modules/,
  dist/, .angular/ and test-results/.
- Never edit openspec/, docs/ or anything outside this folder. Do not commit.
- Throwaway code: hard-code freely.

## FINDINGS.md format

Verdict (VALIDATED / PARTIAL / INVALIDATED) per question; What worked; What didn't;
Surprises; ADR impact (for each ADR above: keep, amend or supersede, with the reason and
proposed wording); How to reproduce (exact commands, versions of Node, Angular and packages).
