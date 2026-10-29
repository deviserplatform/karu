# Karu: handoff from the claude.ai planning chat (28 Oct 2026)

## What Karu is
A model-driven application platform. YAML models (application, UI, infrastructure) are
interpreted at runtime by a .NET runtime and rendered by a generic Angular 22 + Tailwind v4
web UI. No generated source code. Developers write C# extensions behind contracts declared
in YAML. Internal tool first, open source later. Open-source dependencies only: no
commercial libraries and no paid tiers.

## Sources of truth (read these, not this file, for details)
- docs/design/karu-design-plan.md: the design plan. This repository copy is the source of
  truth since 29 Oct 2026; the claude.ai doc it was exported from is no longer updated
- docs/adr/: ADR-0001 to ADR-0020 = decisions D1 to D20; 19 Accepted, 0019 Proposed
- AGENTS.md: conventions for every agent
- docs/handoff/agent-dev-setup.md: how the agent tooling (Hermes, OpenSpec, delegated apply) is set up
- openspec/: OpenSpec config, specs and changes

## Key decisions (details in the ADRs)
- D1 one YAML file per layer per feature; D9 domain concepts live in the application model
- D2 conditions in YAML are structured (field, operator, value; all/any/not); anything
  more is a named C# rule
- D3 SqlKata compiles SQL, Dapper executes it, both behind a query-compiler interface
- D4 untyped record API first, typed C# via a Roslyn source generator in Phase 3;
  D5 extensions run in-process behind one invoker with JSON-serialisable contracts
- D6 platform generates SQL migrations from the model diff; people or agents review
- D7 default UI computed at runtime, UI YAML holds overrides only;
  D8 layouts are compiled Angular components, colours and typography runtime CSS variables
- D10 hot reload in development, restart with migrations in production
- D11 BAs author in VS Code with JSON Schemas and Git
- D13 Quartz.NET; D14 .NET 10 LTS; SQLite for MVP, PostgreSQL and SQL Server later
- D15 references by name (Feature.Element); D16 schema version field from day one;
  D17 YAML scenario tests + C# unit tests + Playwright smoke tests;
  D18 MVP includes audit trail, localisation-ready labels, a row-level filter hook

## Pilot (D20)
Back office of a consumer-electronics web shop. Proposed features: catalogue, inventory,
orders, customers, returns. The storefront comes later. First Phase 1 entity: Product
(SKU, name, brand, category, price, warranty months).

## Agent setup, as it stands
- Windows + WSL2 Ubuntu. Repository at /mnt/d/Projects/Karu/karu (moving it to ~/src/karu
  would speed up builds and Git; not done yet).
- Hermes Agent v0.22.5 on the Claude Pro subscription via the official
  claude-subscription-directsdk plugin (drives the Claude Code CLI).
  Main model Opus 5.5; delegation.model Sonnet 5.5; max_concurrent_children 1 (Pro limits).
- OpenSpec with Hermes skills in .hermes/skills/openspec-* (profile includes verify) and a
  project skill karu-apply-delegated (delegated apply in waves).
- Lessons from setup:
  - Never paste blocks into ~/.hermes/config.yaml; use `hermes config set`.
  - Keep ANTHROPIC_API_KEY and ANTHROPIC_TOKEN out of ~/.hermes/.env; a stale token caused
    HTTP 401 errors.
  - Restart the Hermes gateway after any provider or key change.
- Unverified: delegation.worktree_isolation (v0.22.5 flags it as unknown). Test pending.

## Progress and next steps
1. Done: Phase 0 decisions recorded as ADRs.
2. Next: Phase 0 spikes, briefs first, one at a time, each only inside spikes/<name>/ and
   ending with FINDINGS.md:
   - data access: SqlKata + Dapper on SQLite and PostgreSQL
   - extension typing and in-process hosting
   - Angular renderer drawing a list and a form from metadata, with a Tailwind theme build
   - YAML schema and validator with file:line errors in VS Code
   Spike code is throwaway; findings may change ADRs.
3. Then Phase 1: /openspec-propose the walking skeleton with the Product entity.

## Open items
- D19 scale and performance targets (set with the pilot)
- D12 which OpenID Connect provider (needed in Phase 4)
- Worktree isolation test
- Claude Code and Hermes share the same Pro limits; use one agent at a time per branch.
