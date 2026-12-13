# Karu — Phase 5 plan: MVP hardening

Nov 15, 2026 · @Karthick · follows [karu-design-plan.md](karu-design-plan.md) and [karu-phase-4-plan.md](karu-phase-4-plan.md)

## Summary

Phase 4 connects Karu to the outside world: ports, jobs and escalation, OIDC sign-in and `.sql` reports. Phase 5 makes the MVP fit to
hand to a BA: a proper back-office shell with themes and dark mode, YAML scenario tests a BA can write, CI that checks every change, and a
final run of the MVP exit criteria (D20). It is **three OpenSpec changes and one gate stage**, run in order.

**Before you start.** Finish Phase 4 first: stage 4.4 (`add-sql-queries`, proposed on `feat/add-sql-queries`) through block D, then the
4.5 gate and docs close. Every stage below starts from a `main` that has them.

**Gate (the design plan's "MVP exit criteria met", from ADR-0020, made testable).** On the sample, with no change under `src/`, `web/`,
`schemas/` or `tests/`: (1) a BA adds the `inventory` feature with YAML, scenarios and a generated migration only; (2) a developer adds
the `AvailableStock` calculation in a new extension project only; (3) the running app shows and returns the model commit it runs, and the
audit trail records it. CI is green on that pull request, and the app looks right in light and dark mode.

| In scope | Out of scope |
| --- | --- |
| Back-office shell: activity bar, sidebar panel, status bar (ADR-0008) | Custom UI components (design plan: not in the MVP) |
| Tailwind 4.3, semantic component classes with `@apply`, light and dark mode | `visibleWhen`, `placement` and `parameters` UI hints: built when a feature needs one |
| Model themes: `themes/<name>/theme.css` loaded at runtime, no rebuild (ADR-0008) | A web editor for BAs (ADR-0011: after the pilot) |
| YAML scenario tests and `karu test` (ADR-0017, build step 9) | `karu rename`, `diff` and `scaffold` (D15: the validator already fails on a missed rename; generating a model from an existing database was later decided in [ADR-0044](../adr/0044-generate-the-model-from-an-existing-database.md), `karu db import`) |
| CI workflow, `karu migrations check`, licence check | Containers, SQL Server, external notification channels, data providers |
| App repository kit: VS Code settings, agent guide, CODEOWNERS example, agent commit trailers | Purge of personal data (decide before the pilot holds real customers) |

## Decisions settled up front

Each propose prompt below already contains these, so Opus confirms them in `design.md` and does not reopen them. To change one, edit the
prompt before you paste it.

| Question | Decision | Stage |
| --- | --- | --- |
| Tailwind version | `tailwindcss` and `@tailwindcss/postcss` move to `~4.3.0`; nothing else in `package.json` changes. `source(none)` and `@source "./app"` stay (ADR-0008) | 5.1 |
| Reusable styling | Semantic classes (`btn`, `btn-primary`, `input`, `card`, `badge`, `data-table`, `nav-item` and so on) are defined once with `@apply` inside `@layer components` in the global stylesheet, built only from token utilities (`bg-surface`, `text-ink`). Markup uses them instead of long utility strings; utilities stay for layout only (flex, grid, gap, widths). No raw palette colours (`bg-blue-500`) in templates; a plain Node script in `web/scripts/` fails the build if one appears. No `@apply` in component `styles` | 5.1 |
| Light and dark | Semantic CSS variables carry both modes: light values in `@theme static`, dark values under `[data-theme="dark"]` on `<html>`, plus `color-scheme`. A `dark:` variant is defined with `@custom-variant dark (&:where([data-theme=dark], [data-theme=dark] *))` for the rare case a token cannot cover. Default follows `prefers-color-scheme`; a toggle picks light, dark or system, kept in `localStorage`; a small inline script in `index.html` sets the mode before first paint | 5.1 |
| Shell layout | VS Code style: a narrow left **activity bar** with one icon per navigation group, and platform items (notifications with count, theme toggle, user menu) at its bottom; a **sidebar panel** beside it lists the selected group's pages and views. Clicking the active icon, or the panel's collapse button, collapses the panel; the state is kept in `localStorage`. Below `md` the activity bar stays and the panel opens as an overlay that closes on navigation or Escape. A slim **status bar** at the bottom shows the model commit. Every existing `data-testid` survives | 5.1 |
| Icons | A navigation group may name an `icon` from a fixed list in `schemas/ui.schema.json` (an `enum`); unknown names fail at load with file:line; no icon shows the label's first letter. The SVGs are copied from Lucide (ISC) into one renderer file with its licence notice; no npm icon package | 5.1 |
| Model themes | `theme: <name>` in `app.yaml` picks `themes/<name>/theme.css`. The runtime serves it at `/theme.css` (an empty file when none is set) and the renderer loads it after its own CSS, so its values win. It may hold only custom-property declarations in `:root` and `[data-theme="dark"]` blocks; `karu validate` checks that with a line-based check (no CSS parser package) | 5.1 |
| Scenario format | `features/<f>/<f>.scenarios.yaml` as in the pilot model: `given` inserts entity rows directly (no rules, events or approvals; references by the target's unique field; children nested in the root); `when` is one step or a list (`command` + `on`, `create`, `update`, `delete`, `approve`, `reject`), each `as: { user }` or `as: { role }`; `expect` lists rows that must each match one live record on the listed fields, `Approval` and `Notification` rows, or `rejected` with `errors`, or `forbidden`. No `Approval` rows in `given`: reach approval states through `when` steps | 5.2 |
| Scenario runs | `karu test <folder> [feature]` runs each scenario on a fresh SQLite database with the migrations applied, the extensions' build output loaded, a fixed clock (`now:` optional), the Development connector bindings and no jobs. It prints one line per scenario and, for a failure, the file:line and expected against actual; exit code 1 on any failure. SQLite only (ADR-0017) | 5.2 |
| CI | One GitHub Actions workflow on push and pull request, actions pinned by full commit SHA, `permissions: contents: read`: backend tests with a PostgreSQL service, `karu validate`, `karu migrations check` and `karu test` on the sample, frontend build and Playwright, licence check. `sdk-consumers.yml` stays as it is | 5.3 |
| Licence check | A .NET 10 file-based app, `tools/licence-check.cs`, reads NuGet licences (from `project.assets.json` and the package cache) and npm licences (from `web/node_modules`), compares them to `tools/licences.allow.txt` (SPDX ids, plus named package exceptions with a reason) and fails naming package, version and licence. No new package | 5.3 |
| Agent commits | Agents commit under their own identity. Authors listed in `.github/agent-authors.txt` must add a `Requested-by:` trailer; a CI step checks every commit of a pull request | 5.3 |

## Stages

| Stage | OpenSpec change | Delivers | Needs |
| --- | --- | --- | --- |
| 5.1 | `add-backoffice-shell` | Tailwind 4.3, component classes, activity bar, sidebar panel, status bar, light and dark mode, group icons, model themes | Phase 4 |
| 5.2 | `add-scenario-tests` | `*.scenarios.yaml`, its JSON Schema, validation, `karu test`, sample scenarios | Phase 4 |
| 5.3 | `add-ci-and-governance` | `ci.yml`, `karu migrations check`, licence check, app repository kit, agent trailers | 5.2 |
| 5.4 | none (gate and docs) | The `inventory` feature as a BA, the `AvailableStock` calculation as a developer, traceability check, docs close | all |

Strictly sequential: Hermes runs one child at a time on the Pro plan (`max_concurrent_children: 1`). 5.1 and 5.2 touch different files and
may swap order; 5.3 needs `karu test`.

The shell, roughly (wide screens):

```text
┌──┬──────────────────┬──────────────────────────────────────────┐
│▣ │ CATALOGUE      « │  Products                                │
│▤ │  Products        │  ┌────────────────────────────────────┐  │
│☺ │  Draft products  │  │ filter bar · view picker           │  │
│  │  Brands          │  │ data-table                         │  │
│  │  Categories      │  └────────────────────────────────────┘  │
│🔔│                  │                                          │
│◐ │                  │                                          │
│👤│                  │                                          │
├──┴──────────────────┴──────────────────────────────────────────┤
│ model 3f2a91c · Manager                                        │
└────────────────────────────────────────────────────────────────┘
 activity  sidebar panel           main                 status bar
```

## How to run one iteration

The same loop as Phase 4. **Terminal** blocks go into a normal shell at the repository root; **Hermes** blocks go into a `hermes`
session started at the repository root. Every Hermes prompt below is complete: paste it as it is.

| Block | Where | What happens | Your gate |
| --- | --- | --- | --- |
| A Propose | Terminal, then Hermes, then Terminal | Branch; Opus writes proposal, specs, design and tasks; you commit | Read the proposal; fix it with `/openspec-update-change` before committing |
| B Apply | Terminal, then Hermes | Sonnet workers build the task groups in waves; Opus merges and tests | Watch with Ctrl+T; `/stop` if it loops |
| C Verify | Terminal, then Hermes | Both gates, then an independent `/review` | Read the review; send fixes back with the fix prompt below |
| D Archive | Hermes, then Terminal | Delta specs fold into `openspec/specs/`; commit, push, PR | Merge the PR |

**Fix prompt** (block C, when the review finds problems; replace the numbers and the change name):

```text
Fix review findings 1, 2 and 4 for <change> as one small wave of task groups, then rerun the backend gate with KARU_TEST_POSTGRES and,
if the renderer changed, the frontend gate. Report what you fixed and what you left, with reasons.
```

Rules for every stage:

- **One agent per branch.** Hermes and Claude Code share the Pro limits; do not run both on the same branch at once.
- **Names.** Branches are `feat/<change>`; worker commits are `<change>: group <n>`; only the planner edits `openspec/`.
- **Slow host.** The repository is on `/mnt/d`; give `dotnet test`, `npm ci` and git merges 600 s timeouts.
- **PostgreSQL.** Run `podman start karu-postgres` before block B.
- **Hard groups.** If a task group fails twice, ask Opus to split it or do it itself; do not raise `max_iterations` first.
- **Packages.** No new NuGet or npm package in Phase 5. Stage 5.1 only raises the Tailwind version.

---

## Stage 5.1 — `add-backoffice-shell`

**Status:** done, archived 2026-11-17.

**Why first.** The pilot users see the shell on every page, and the gate checks light and dark mode.

**Scope.** Tailwind 4.3. A component layer in `web/src/styles.css` (or a file it imports) with the semantic classes, and every template
moved onto them. Tokens for both modes, the `dark` custom variant and the mode toggle. The VS Code-style shell replacing today's blue
header and top navigation, as settled. `icon` on navigation groups in `*.ui.yaml`, carried in the metadata. Model themes: `theme:` in
`app.yaml`, `themes/<name>/theme.css`, served at `/theme.css`. Sample: icons on its navigation groups and a `themes/backoffice/theme.css`
that changes the primary colour in both modes.
**Relies on:** ADR-0007, ADR-0008, ADR-0016, ADR-0024. **Models touched:** UI (`icon`), manifest (`theme`), renderer.
**Packages:** `tailwindcss` and `@tailwindcss/postcss` raised to `~4.3.0`; nothing new.
**Gate:** the existing Playwright suite passes unchanged except for tests of the old header; new tests show the panel collapsing and
staying collapsed after a reload, the overlay panel on a phone viewport, the dark toggle setting `data-theme` and surviving a reload, and
a change to `theme.css` showing after a browser reload with no rebuild. By hand: every page looks right in light and dark mode.

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-backoffice-shell
hermes
```

```text
/openspec-propose add-backoffice-shell: the back-office shell, component classes, light and dark mode, and model themes per ADR-0008.
(1) Raise tailwindcss and @tailwindcss/postcss to ~4.3.0 (first run npm view tailwindcss@4.3 version; if no 4.3 release exists, stop and
say so); change nothing else in package.json; keep source(none) and @source "./app". (2) Define semantic component classes once with
@apply inside @layer components in the global stylesheet, built only from the token utilities: at least btn, btn-primary,
btn-secondary, btn-danger, btn-ghost, btn-icon, input, select, field-label, field-error, card, badge (one variant per intent), data-table,
dialog, alert-error, toolbar, nav-item, nav-item-active, activity-item, panel, status-bar. Move every template under web/src/app onto
them, keeping utilities for layout only; no raw palette colours in templates, enforced by a plain Node script in web/scripts/ run before
ng build; no @apply in component styles. (3) Light and dark: semantic tokens (keep today's names, add what the shell needs, such as
sidebar, activity, hover, focus, success and warning) with light values in @theme static and dark values under [data-theme="dark"] on
html, plus color-scheme; define @custom-variant dark (&:where([data-theme=dark], [data-theme=dark] *)); default follows
prefers-color-scheme; a toggle picks light, dark or system, kept in localStorage; a small inline script in index.html sets the mode
before first paint. Dark text on dark surfaces must reach WCAG AA contrast. (4) Shell, VS Code style, replacing the blue header and the
top navigation: a narrow left activity bar with one icon button per navigation group from the metadata, and at its bottom the
notifications bell with its count, the theme toggle and the user menu (dev user switch and sign-out stay as they are); a sidebar panel
beside it lists the selected group's pages and views with nav-item-active on the current one; clicking the active icon or the panel's
collapse button collapses the panel, kept in localStorage; below md the activity bar stays and the panel opens as an overlay that closes
on navigation or Escape; a slim status bar at the bottom shows the model commit (footer-commit) and the user's roles; a slim title row
above main shows the app label and page title. Accessible: nav landmarks with labels, aria-pressed and aria-expanded on the icons,
visible focus rings from a token, full keyboard use. Keep every existing data-testid so the Playwright suite keeps passing; change only
tests of the old header. (5) icon on navigation groups in *.ui.yaml, an enum of about 16 names in schemas/ui.schema.json (draft-07 subset
per ADR-0011), unknown names fail at load with file:line, carried in the metadata; no icon shows the label's first letter; the SVGs are
copied from Lucide (ISC) into one renderer file with its licence notice, no npm package; a test checks every enum name has an SVG.
(6) Model themes: theme: <name> in app.yaml picks themes/<name>/theme.css; the runtime serves it at /theme.css (an empty file when no
theme is set); the renderer loads it after its own CSS so its values win; it may hold only custom-property declarations inside :root and
[data-theme="dark"] blocks, which karu validate checks line by line with file:line errors (no CSS parser package); a theme change needs
only a browser reload. Sample: icons on the backoffice navigation groups and themes/backoffice/theme.css changing the primary colour in
both modes. Amend ADR-0008's More Information with the shell, the component layer and dark mode. Relies on ADR-0007, 0008, 0016, 0024.
Touches the UI model, the manifest and the renderer. No new package. Plan groups: Tailwind upgrade, tokens and component layer; shell
and mode toggle; templates moved onto the component classes (split by template so files stay disjoint); icon keyword, schema and
metadata; model themes in the validator and runtime; sample, Playwright tests and docs.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md, docs/design/karu-phase-5-plan.md (this stage, including the
shell sketch), the ADRs named above, web/src/app/app.ts, web/src/styles.css, and the newest folder in openspec/changes/archive/ as the
pattern for proposal, design and tasks. Add only the keywords this change builds to the JSON Schemas. tasks.md follows that pattern:
waves, shared rules, and per group the files, an exact test command, the backend gate with KARU_TEST_POSTGRES, the frontend gate, and
disjoint files per group; split any group too large for one Sonnet session (150 turns). Do not implement anything. When done, run
openspec validate add-backoffice-shell and list open questions.
```

```bash
git add openspec && git commit -m "openspec: propose add-backoffice-shell" && git push -u origin feat/add-backoffice-shell
```

**B. Apply**

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-backoffice-shell
```

**C. Verify** (then open the sample in the browser and check every page in light and dark mode, wide and phone width)

```bash
export PATH=$HOME/.dotnet:$PATH
export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"
openspec validate add-backoffice-shell && dotnet test Karu.slnx
dotnet run --project src/Karu.Cli -- validate samples/backoffice
(cd web && npm ci && npm run build && npx playwright test)
```

```text
/review the add-backoffice-shell branch against its proposal and specs. Focus: long utility strings or raw palette colours left in
templates; @apply outside the global component layer; tokens missing a dark value or failing contrast in dark mode; a flash of the wrong
mode on load; the panel state or mode breaking when localStorage throws; keyboard and screen-reader use of the activity bar and the
overlay panel; data-testids that disappeared; the theme file served or accepted with anything but custom properties; CSS class names
reaching the UI model; and any npm package added besides the Tailwind version raise.
```

**D. Archive**

```text
/openspec-archive-change add-backoffice-shell
```

```bash
git add -A && git commit -m "openspec: archive add-backoffice-shell" && git push
```

Then open the pull request into `main` on GitHub and merge it.

---

## Stage 5.2 — `add-scenario-tests`

**Status:** done, archived 2026-11-20.

**Implemented:** shared scenario schema and KARU328 name validation; `karu test <folder> [feature]`
with a fresh migrated SQLite database, fixed clock, persisted dev/synthetic identities, real engines and
partial entity/approval/notification checks. The executable backoffice sample has eleven independent
cases and ManagerReview followed by FinanceReview. See the [format](scenario-test-format.md) and
[run instructions](../../CONTRIBUTING.md#model-scenarios). The full pilot is design-only; its order examples
are checked through a declaration projection, without building or executing its missing extensions.
Phase 5.3 CI/app-kit work and external notification channels remain separate. The workflow below is
retained as the original implementation plan; this change is not archived by implementation.

**Why.** Exit criterion 1 needs a BA to prove a feature works without writing code (ADR-0017, build step 9).

**Scope.** The scenario format and runs, as settled. A new `schemas/scenarios.schema.json` (draft-07 subset, ADR-0011). `karu validate`
resolves every name in a scenario (entities, fields, commands, steps, users, roles) and fails with file:line. `karu test` as settled.
Sample: scenarios in catalogue and customers covering a rule refusal, a transition, a forbidden command, a two-step approval and a
notification. The pilot model's `orders.scenarios.yaml` is the format's starting point; correct it where the settled format differs.
**Relies on:** ADR-0015, ADR-0017, ADR-0022, ADR-0025, ADR-0027. **Models touched:** a new scenarios file per feature; no change to the
application, UI or infrastructure models.
**Gate:** `karu test samples/backoffice` passes; breaking one expectation fails with its file:line and expected against actual; a typo
in a command name fails `karu validate`.

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-scenario-tests
hermes
```

```text
/openspec-propose add-scenario-tests: YAML scenario tests per ADR-0017 (pilot build step 9), starting from
docs/design/pilot-model/features/orders/orders.scenarios.yaml. A feature may have features/<f>/<f>.scenarios.yaml with scenarios: (name,
optional now, given, when, expect). Settled: given inserts entity rows directly, without rules, events or approvals, keyed by entity name
(Feature.Entity across features, ADR-0015), with references written as the target's unique field value and children nested in the
aggregate root's row; given holds no Approval rows (reach approval states through when steps). when is one step or a list: command with
on, create with entity and set, update with entity, the record and set, delete, approve and reject with record, step and optional comment;
each step runs as: { user } (a devIdentity user) or as: { role } (a synthetic user with that role) through the normal engines, so
permissions, rules, handlers, events, approvals, notifications and audit all apply. expect: entity rows that must each match one live
record on the listed fields only; Approval rows (record, step, state) and Notification rows (to, message); or rejected: true with errors
(rule or field), or forbidden: true. A step that fails unexpectedly fails the scenario unless it is the last step and expect says
rejected or forbidden. Runs: karu test <folder> [feature] runs each scenario on a fresh SQLite database with the migrations applied, the
extensions' build output loaded (Karu never builds them), a fixed clock through TimeProvider (now, default a fixed instant), the
Development connector bindings and no jobs; it prints one line per scenario and, for each failure, the file:line, expected and actual;
exit code 1 on any failure. SQLite only. Add schemas/scenarios.schema.json (draft-07 subset per ADR-0011); karu validate checks every
name a scenario uses and fails with file:line and a new KARU code. Sample: scenarios in catalogue and customers covering a rule refusal, a
state transition, a forbidden command, the two-step ProductApproval with decisions, and a notification. Update the pilot model's
orders.scenarios.yaml to the settled format. Relies on ADR-0015, 0017, 0022, 0025, 0027. Touches no application, UI or infrastructure
model keyword. No new package. Plan groups: schema and loader, validation of names, the runner (database, clock, steps), expectations
and reporting, the karu test command, sample scenarios and docs.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md, docs/design/karu-phase-5-plan.md (this stage), the
pilot-model README and the ADRs named above, src/Karu.Extensions.Testing (reuse what fits), and the newest folder in
openspec/changes/archive/ as the pattern for proposal, design and tasks. tasks.md follows that pattern: waves, shared rules, and per group
the files, an exact test command, the backend gate with KARU_TEST_POSTGRES, and disjoint files per group; split any group too large for
one Sonnet session (150 turns). Do not implement anything. When done, run openspec validate add-scenario-tests and list open questions.
```

```bash
git add openspec && git commit -m "openspec: propose add-scenario-tests" && git push -u origin feat/add-scenario-tests
```

**B. Apply**

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-scenario-tests
```

**C. Verify**

```bash
export PATH=$HOME/.dotnet:$PATH
export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"
openspec validate add-scenario-tests && dotnet test Karu.slnx
dotnet run --project src/Karu.Cli -- validate samples/backoffice
dotnet run --project src/Karu.Cli -- test samples/backoffice
```

```text
/review the add-scenario-tests branch against its proposal and specs. Focus: steps that bypass the engines (permissions, rules, row
filters, approvals or audit skipped); given rows leaking between scenarios; a clock that is not fixed; expectations that pass on an empty
result; soft-deleted rows matching expectations; references in given resolved to the wrong record; error output without file and line;
the runner writing to the sample's own database; and any logic creeping into the scenario format.
```

**D. Archive**

```text
/openspec-archive-change add-scenario-tests
```

```bash
git add -A && git commit -m "openspec: archive add-scenario-tests" && git push
```

Then open the pull request into `main` on GitHub and merge it.

---

## Stage 5.3 — `add-ci-and-governance`

**Why.** Exit criterion 3 and the traceability rules need every change checked and every author named.

**Scope.** `karu migrations check <folder>`: exit 1 when the model differs from the snapshot or a declared dialect lacks a script; it
writes nothing. `.github/workflows/ci.yml` and the licence check, as settled. An app repository kit in `samples/backoffice/`:
`.vscode/settings.json`, `extensions.json` and `tasks.json` as ADR-0011 describes; an `AGENTS.md` agent guide for app repositories; a
`CODEOWNERS.example` (BAs `features/`, designers `themes/`, developers `extensions/` and `migrations/`). `.github/agent-authors.txt` and
the `Requested-by:` check. A short "Branch protection" section in the root `README.md` listing the GitHub settings to switch on by hand.
**Relies on:** ADR-0006, ADR-0011, ADR-0017, ADR-0020. **Models touched:** none.
**Gate:** CI is green on the pull request; a model change without a migration fails `migrations check`; a package with a licence not on
the allow list fails the licence check; an agent commit without `Requested-by:` fails the trailer check.

**Status:** done, archived 2026-11-21 and merged (PR #25).

**A. Propose**

```bash
git switch main && git pull && git switch -c feat/add-ci-and-governance
hermes
```

```text
/openspec-propose add-ci-and-governance: CI and the traceability rules from the design plan. (1) karu migrations check <folder>: exit 1,
naming each difference, when the model differs from migrations/model-snapshot.json or a declared dialect lacks a script for a number;
it writes nothing; add it to the CLI usage text. (2) .github/workflows/ci.yml on push and pull_request, permissions contents: read,
actions pinned by full commit SHA (reuse the SHAs in sdk-consumers.yml; look up any other with gh api and note its version in a comment),
a timeout per job: backend build and dotnet test Karu.slnx with a postgres service container and KARU_TEST_POSTGRES set; karu validate,
karu migrations check and karu test on samples/backoffice; web npm ci, npm run build, npx playwright install --with-deps chromium and npx
playwright test; the licence check. Keep sdk-consumers.yml unchanged. (3) Licence check: a .NET 10 file-based app tools/licence-check.cs
(run with dotnet run tools/licence-check.cs) reading NuGet licences from obj/project.assets.json and the package cache, and npm licences
from web/node_modules, compared with tools/licences.allow.txt (SPDX ids such as MIT, Apache-2.0, BSD-2-Clause, BSD-3-Clause, ISC, 0BSD,
PostgreSQL, plus named package exceptions each with a reason); it fails naming package, version and licence; no new package; list in
design.md every exception you needed. (4) App repository kit in samples/backoffice: .vscode/settings.json mapping app.yaml, *.app.yaml,
*.ui.yaml, *.scenarios.yaml and the infra files to the schemas (YAML 1.2, SchemaStore off), extensions.json recommending
redhat.vscode-yaml, tasks.json with a validate task and problem matcher, per ADR-0011; an AGENTS.md agent guide for app repositories
(folder layout, which files each role owns, naming, the validate, test and migrations commands, never hand-edit a generated migration
without saying so in the commit, commit trailers); CODEOWNERS.example with BAs on features/, designers on themes/, developers on
extensions/ and migrations/. (5) Agent identity: .github/agent-authors.txt lists agent author emails; a CI step on pull_request fails
when a commit by a listed author has no Requested-by: trailer; document in the agent guide how Hermes sets its own git author. (6) A
short Branch protection section in the root README.md: required review, required CI checks, no force push on main. Relies on ADR-0006,
0011, 0017, 0020. Touches no model. No new package. Plan groups: migrations check, CI workflow, licence check, app repository kit,
agent trailer check and docs.
Read first: AGENTS.md, openspec/config.yaml, docs/design/karu-design-plan.md (Traceability and tooling), docs/design/karu-phase-5-plan.md
(this stage), the ADRs named above, .github/workflows/sdk-consumers.yml, src/Karu.Cli/Program.cs, spikes/yaml-validator/VSCODE-CHECK.md,
and the newest folder in openspec/changes/archive/ as the pattern for proposal, design and tasks. tasks.md follows that pattern: waves,
shared rules, and per group the files, an exact test command, the backend gate with KARU_TEST_POSTGRES, and disjoint files per group;
split any group too large for one Sonnet session (150 turns). Do not implement anything. When done, run openspec validate
add-ci-and-governance and list open questions.
```

```bash
git add openspec && git commit -m "openspec: propose add-ci-and-governance" && git push -u origin feat/add-ci-and-governance
```

**B. Apply**

```bash
podman start karu-postgres
hermes
```

```text
/karu-apply-delegated add-ci-and-governance
```

**C. Verify** (then open the pull request and wait for CI; open `samples/backoffice` in VS Code and run the check in
`spikes/yaml-validator/VSCODE-CHECK.md`)

```bash
export PATH=$HOME/.dotnet:$PATH
export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu"
openspec validate add-ci-and-governance && dotnet test Karu.slnx
dotnet run --project src/Karu.Cli -- migrations check samples/backoffice
dotnet run tools/licence-check.cs
```

```text
/review the add-ci-and-governance branch against its proposal and specs. Focus: actions not pinned by SHA or with write permissions;
secrets or tokens in the workflow; CI steps that pass when a command fails (pipes, || true, continue-on-error); migrations check missing a
dropped field, a renamed field or a missing PostgreSQL script; packages the licence check skips (transitive NuGet, nested npm); licence
exceptions without a reason; the trailer check passing on merge commits or on a force-pushed range; and the agent guide contradicting
AGENTS.md or the ADRs.
```

**D. Archive**

```text
/openspec-archive-change add-ci-and-governance
```

```bash
git add -A && git commit -m "openspec: archive add-ci-and-governance" && git push
```

Then open the pull request into `main` on GitHub, switch on the branch protection settings from the README, and merge it.

---

## Stage 5.4 — MVP gate and documents

**Status:** done 2026-11-21 on `feat/mvp-gate`. Gate failure: platform tests pin the two-feature sample; inventory is kept out of the committed sample.

No OpenSpec change. Three direct Hermes tasks on one branch: the BA step, the developer step, then the docs close. The first two are the
exit criteria themselves, so a step that needs a platform change is a **gate failure**: Hermes stops and reports it, and you decide
whether it becomes a small OpenSpec change first.

```bash
git switch main && git pull && git switch -c feat/mvp-gate
podman start karu-postgres
hermes
```

**Step 1 — a BA adds a feature** (exit criterion 1; a person can do this step instead of Hermes)

```text
Act as a business analyst on samples/backoffice. Add the inventory feature using YAML and the Karu CLI only. Start from
docs/design/pilot-model/features/inventory/; keep only keywords the JSON Schemas in schemas/ accept today; leave out computed fields,
which need a developer (step 2); list everything you left out and why. Write features/inventory/inventory.app.yaml, inventory.ui.yaml
(navigation group with an icon) and inventory.scenarios.yaml (three or four scenarios: a valid create, a refused one, a permission
refusal and a state change if the feature has one); add inventory to app.yaml features and grant the existing roles; run
dotnet run --project src/Karu.Cli -- migrations add samples/backoffice add_inventory and review the generated SQLite and PostgreSQL
scripts. You may edit only samples/backoffice/app.yaml, samples/backoffice/features/inventory/ and the generated files under
samples/backoffice/migrations/. Never edit src/, web/, tests/, schemas/ or any extensions/ folder. If something cannot be done without
them, stop and report it as a gate failure with the reason. Then run dotnet build Karu.slnx, karu validate, karu migrations check and karu test on
samples/backoffice, migrate a fresh copy of the sample, and run dotnet test Karu.slnx. Commit as "mvp-gate: inventory feature (BA)" with
a Requested-by: Karthick trailer.
```

**Step 2 — a developer adds a calculation** (exit criterion 2)

```text
Act as a developer on samples/backoffice. Add the AvailableStock calculation (onHand minus reserved) to the inventory feature without
touching the platform. Create samples/backoffice/extensions/Inventory.Extensions and Inventory.Extensions.Tests following
Catalogue.Extensions and its tests (typed records through the generator), declare the AvailableStock contract and
available: { type: int, computed: AvailableStock, stored: true } in inventory.app.yaml, show available in the inventory list, generate the
migration with karu migrations add, and add one scenario that checks available. You may add the two projects to Karu.slnx and nothing
else outside samples/backoffice. Never edit src/, web/, tests/ or schemas/; if you must, stop and report it as a gate failure. Build the
extension, then run karu validate, karu migrations check and karu test on samples/backoffice, and dotnet test Karu.slnx. Commit as
"mvp-gate: AvailableStock calculation (developer)" with a Requested-by: Karthick trailer.
```

**Exit criterion 3 by hand** (traceability; run the sample as in `src/Karu.Runtime/README.md`, then):

```bash
git rev-parse HEAD
curl -sI http://localhost:5180/api/metadata | grep -i x-karu-model-commit
```

Both show the same commit; so do the status bar in the browser and the `model_commit` of an audit row written after you save a stock item.

**Gate checklist** (tick each by running it):

- [x] Step 1 finished with no file changed under `src/`, `web/`, `tests/`, `schemas/` or `extensions/` (`git diff --stat main -- src web tests schemas samples/backoffice/extensions` after step 1 is empty).
- [x] Step 2 finished with no file changed under `src/`, `web/`, `tests/` or `schemas/`.
- [x] The model commit matches in `git rev-parse HEAD`, the `X-Karu-Model-Commit` header, the status bar and the audit row.
- [x] Inventory pages look right in light and dark mode, wide and phone width.
- [x] The VS Code check in `spikes/yaml-validator/VSCODE-CHECK.md` passes on `samples/backoffice`.
- [x] CI is green on the pull request.

**Step 3 — close Phase 5 and the MVP in the docs**

```text
Close Phase 5 and the MVP in the docs only; do not edit src/, tests/, web/, samples/ or openspec/. (1) In
docs/design/karu-design-plan.md add one build-status row per Phase 5 change from docs/design/karu-phase-5-plan.md with its real archive
date from openspec/changes/archive/, a row for the MVP gate (branch feat/mvp-gate), and a one-line roadmap follow-up saying the MVP exit
criteria are met, with any gate failure and how it was resolved. (2) In docs/design/pilot-model/README.md mark build step 9 done, update
the "What is new" table (icon, theme, scenarios) and note inventory as built in the sample. (3) In docs/adr/README.md set the status of
ADRs 0008, 0011, 0017 and 0020 to match reality (ADR-0011 is no longer open once the VS Code check passed; say so only if the checklist
says it did). (4) In docs/design/karu-phase-5-plan.md add a one-line status to each stage. Keep each edit minimal and check every claim
against the code and the archive. Commit as "docs: close phase 5" with a Requested-by: Karthick trailer.
```

```bash
git push -u origin feat/mvp-gate
```

Then run the gate checklist, open the pull request into `main` on GitHub and merge it. The MVP is done. Next: the pilot with real users,
then the items the design plan defers (scale targets D19, containers, email, purge of personal data).

---

## Risks

| Risk | Why it matters | Mitigation |
| --- | --- | --- |
| Restyling breaks the browser tests | Every template changes in 5.1 | Every `data-testid` stays; templates move in separate groups, each running the full Playwright suite |
| Component classes drift back to utility strings | Later changes copy long class lists into markup | The palette guard script runs on every build; a review focus item in 5.1 |
| Dark mode is hard to read | Tokens chosen for light mode fail on dark surfaces | Every token has both values; a WCAG AA check by hand at the 5.1 gate |
| Model theme injects arbitrary CSS | A theme file is loaded from the model | Only custom properties in two blocks, checked by `karu validate` |
| Scenario format grows into a test DSL | BAs ask for loops, variables and conditions | The format is data only (given, when, expect); anything else is a C# test |
| CI is slow or flaky on Playwright | Browser tests need system libraries and a running runtime | Chromium only, `--with-deps` on the hosted runner, one retry at most in CI |
| The licence check misses packages | Transitive NuGet and nested npm packages | Review focus item; exceptions need a reason in the allow list |
| The gate needs a platform change | Inventory or its calculation hits a missing keyword | Stated as a gate failure; fix it as a small OpenSpec change, then repeat the step |
| Shared Pro limits | Hermes and Claude Code draw on one allowance | One agent at a time; check Settings → Usage between stages |
