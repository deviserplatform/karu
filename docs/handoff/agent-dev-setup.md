# Agent development setup

Oct 27, 2026 · @Karthick

> **Status:** repository copy of the claude.ai doc tab "Agent dev setup", exported on 2026-10-29 from the
> state of 2026-10-27. This file is now the source of truth. Where it differs from the repository itself,
> `AGENTS.md`, `.hermes/skills/` and `openspec/config.yaml` win (for example, AGENTS.md no longer has the
> `<command>` placeholders shown in the skeleton below). The workflow diagram was redrawn as Mermaid.

Claude Opus 5.5 plans and verifies in the main Hermes session, and Claude Sonnet 5.5 subagents implement OpenSpec task groups in parallel git worktrees, all inside WSL2 on Windows.

## Roles and models

Opus does the judgment work, where mistakes are expensive, and Sonnet does the volume. Hermes's own docs note that worker subagents burn most of a run's tokens, so the worker model is where cost lives ([source](https://hermes-agent.nousresearch.com/docs/user-guide/features/delegation)).

| Role | Runs as | Model | Does |
| --- | --- | --- | --- |
| Planner | Main Hermes session | Claude Opus 5.5 (`claude-opus-5-5`) | Writes proposal, specs, design and tasks; dispatches task groups; merges; verifies |
| Implementers | `delegate_task` subagents, one git worktree each | Claude Sonnet 5.5 (`claude-sonnet-5-5`) | Implement one task group, run its tests, commit on their own branch, report in a fixed JSON shape |
| Reviewer | `/review` background subagent | Claude Opus 5.5 (inherits the main model) | Independent review of the merged change before archiving |
| You | Git and pull requests | — | Approve the proposal, the merge and the archive |

Both tools are MIT-licensed, so they fit the open-source-only rule: [Hermes Agent](https://github.com/NousResearch/hermes-agent) and [OpenSpec](https://github.com/Fission-AI/OpenSpec).

## Workflow

Each change follows one loop: Opus plans, you approve, Sonnet workers build in parallel, and Opus merges, verifies and archives.

```mermaid
flowchart LR
    A[1. Opus proposes<br/>proposal, specs, design, tasks] --> B[2. You approve<br/>review and merge the proposal]
    B --> C[3. Sonnet workers build<br/>one worktree per task group, in waves]
    C --> D[4. Opus merges<br/>and runs build and tests]
    D --> E[5. Opus verifies<br/>and /review]
    E --> F[6. Archive<br/>you merge the pull request]
```

Workers run in waves of independent task groups; a red build sends fix tasks back as the next wave instead of moving on.

## Install on Windows with WSL2

Everything (Hermes, OpenSpec, .NET, Node and the repository) lives inside Ubuntu on WSL2, so agents, builds and tests share one Linux environment. `~/src/karu` stands in for your repository below.

1. In PowerShell as Administrator, install WSL2 with Ubuntu, then reboot:

   ```powershell
   wsl --install
   ```
2. In the Ubuntu terminal, install base tools:

   ```bash
   sudo apt update && sudo apt install -y git curl build-essential
   ```
3. Install the .NET 10 SDK with Microsoft's install script, and add it to your PATH in `~/.bashrc`:

   ```bash
   curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0
   echo 'export DOTNET_ROOT=$HOME/.dotnet; export PATH=$PATH:$DOTNET_ROOT:$DOTNET_ROOT/tools' >> ~/.bashrc
   source ~/.bashrc && dotnet --version
   ```
4. Install Node.js 24 LTS through nvm (see the nvm README for its install line). Angular 22 needs Node.js 22.12 or newer ([source](https://www.netlify.com/changelog/2026-06-01-support-for-angular-v22/)), and OpenSpec needs 20.19 or newer ([source](https://agentic-ai.readthedocs.io/en/latest/Standards/openspec/)).

   ```bash
   nvm install 24 && node --version
   ```
5. Install OpenSpec and the Angular CLI:

   ```bash
   npm install -g @fission-ai/openspec@latest @angular/cli
   ```
6. Install Hermes Agent with the official script, then check it ([source](https://hermesatlas.com/guide/install/)):

   ```bash
   curl -fsSL https://raw.githubusercontent.com/NousResearch/hermes-agent/main/scripts/install.sh | bash
   source ~/.bashrc && hermes doctor
   ```
7. Clone the repository into the Linux file system, not under `/mnt/c`. Builds, Git and Angular's file watching are much slower across the Windows boundary.

   ```bash
   mkdir -p ~/src && cd ~/src && git clone <your-repo-url> karu
   ```
8. Open it from Ubuntu with `code .`. VS Code's WSL extension edits the same files the agents work on.

## Hermes configuration

Hermes runs on your Claude Pro subscription through the official `claude-subscription-directsdk` plugin, which drives the Claude Code CLI; no API key is involved. The main session runs Opus, and `delegation.model` pins every subagent to Sonnet. Children inherit the parent's provider, so both draw on the same subscription.

Set up the subscription route first:

```bash
npm install -g @anthropic-ai/claude-code
claude auth login                  # sign in with your Claude Pro account
claude -p "ping"                   # must answer before you continue
hermes plugins install claude-subscription-directsdk
hermes model                       # pick Claude Subscription DirectSDK, then Opus 5.5; save as default
hermes gateway stop && hermes gateway start
```

Keep `ANTHROPIC_API_KEY` and `ANTHROPIC_TOKEN` out of `~/.hermes/.env` and your shell profile. During setup, a stale token there was picked up by Hermes's credential store and caused HTTP 401 errors. And when `ANTHROPIC_API_KEY` is set, Claude Code bills the API instead of your plan. Restart the gateway after any provider or key change.

`~/.hermes/config.yaml` already contains these sections, so never paste a block into it: duplicate or mis-indented keys break the whole file. Set each value with `hermes config set` instead. The limits are starting values, not tested defaults.

```bash
hermes config set delegation.model claude-sonnet-5-5
hermes config set delegation.worktree_isolation true
hermes config set delegation.max_concurrent_children 1
hermes config set delegation.max_iterations 150
hermes config set delegation.max_spawn_depth 1
hermes config set skills.external_dirs '[/home/<you>/src/karu/.hermes/skills]'
```

The resulting settings:

```yaml
model:
  provider: <set by hermes model: Claude Subscription DirectSDK>
  default: claude-opus-5-5        # planner, verifier and /review

delegation:
  model: claude-sonnet-5-5        # every child; inherits the subscription provider
  worktree_isolation: true        # v0.22.5 flags this key as unknown; confirm with the test below
  max_concurrent_children: 1      # Pro limits; raise on Max or with an API key
  max_iterations: 150             # turns per child; Hermes default is 250
  max_spawn_depth: 1              # flat: workers cannot spawn workers

skills:
  external_dirs:
    - /home/<you>/src/karu/.hermes/skills   # OpenSpec and project skills
```

What each part does:

- **Worktree isolation.** Children branch from the current `HEAD` into `.worktrees/subagent-<id>`, so parallel workers cannot overwrite each other. Each result reports its branch and commits, and Hermes prunes worktrees with no commits ([source](https://hermes-agent.nousresearch.com/docs/user-guide/features/delegation)).
- **Subagents start blank.** They see only the goal and context the planner passes, plus the repository's project context file. That is why the apply skill and `AGENTS.md` below matter.
- **Global pin.** With the default delegation backend there is no per-task model choice, so every child runs on Sonnet. The optional section at the end adds an Opus route for hard task groups.
- **Project skills.** Hermes loads skills from `~/.hermes/skills/` by default; `external_dirs` adds the repository's `.hermes/skills/`, where OpenSpec installs its skills ([source](https://raw.githubusercontent.com/Fission-AI/OpenSpec/e062b9572be933564ba3899d059377dfa1393e32/docs/supported-tools.md)).

## OpenSpec configuration

OpenSpec supports Hermes as a skills-only tool: it writes `.hermes/skills/openspec-*/SKILL.md`, and you invoke them as `/openspec-<skill>` ([source](https://raw.githubusercontent.com/Fission-AI/OpenSpec/e062b9572be933564ba3899d059377dfa1393e32/docs/supported-tools.md)). The default `core` profile lacks `verify`, so switch to a custom selection.

```bash
cd ~/src/karu
openspec init --tools hermes
openspec config profile   # pick: propose, explore, apply, verify, sync, archive
openspec update           # regenerates the skills for that selection
```

That yields these skills: `openspec-propose`, `openspec-explore`, `openspec-apply-change`, `openspec-verify-change`, `openspec-sync-specs` and `openspec-archive-change`. Keep `openspec-apply-change` for tiny changes the planner can finish alone; normal changes go through the delegated apply skill below.

`openspec/config.yaml` injects project context into every artifact and adds rules per artifact; the context is capped at 50 KB ([source](https://openspec.dev/docs/opsx)). The `tasks` rules shape task groups so they can be handed to subagents.

```yaml
schema: spec-driven

context: |
  Product: Karu, a model-driven application platform. YAML models (application,
  UI, infrastructure) are interpreted at runtime; no generated source code.
  Backend: .NET 10, ASP.NET Core. Data: SqlKata compiles SQL, Dapper runs it.
  SQLite for MVP; PostgreSQL and SQL Server later. Migrations are pure SQL.
  Frontend: Angular 22, Tailwind CSS v4 custom theme; the UI model is semantic.
  Extensions: C# libraries implementing contracts declared in YAML.
  Rules: no logic in YAML. Open-source dependencies only; no commercial or
  paid-tier libraries. Design decisions are ADRs in docs/adr/.

rules:
  proposal:
    - Name the design decisions (ADR numbers) the change relies on
    - List which models the change touches (application, UI, infrastructure)
  specs:
    - Use SHALL or MUST, with Given/When/Then scenarios
  design:
    - Keep layer rules; the application model never references UI or infrastructure
    - Anything with loops or branching goes to a C# extension, never to YAML
  tasks:
    - Group tasks under numbered headings; each group must be buildable on its own
    - For each group, list the files it touches and the exact test command
    - State dependencies between groups explicitly, such as "after group 2"
    - Split any group too large for one subagent session
```

The `docs/adr/` path assumes Phase 0 records decisions as ADRs there; change it if they live elsewhere.

## Delegated apply skill

This project skill replaces OpenSpec's single-agent apply for normal changes. Opus reads the change and dispatches task groups in waves; Sonnet workers implement them in worktrees; Opus merges, tests and ticks `tasks.md`. Its folder name avoids the `openspec-` prefix, because `openspec update` rewrites those folders.

Save it as `.hermes/skills/karu-apply-delegated/SKILL.md`:

```markdown
---
name: karu-apply-delegated
description: Implement an approved OpenSpec change by delegating its task groups to subagents in isolated worktrees, then merge, test and tick tasks.md.
---

# Delegated apply

Input: a change name under openspec/changes/<change>/.

1. Run `openspec validate <change>`. Stop and report on any error.
2. Read proposal.md, design.md, the delta specs and tasks.md.
3. Plan waves: a wave holds every task group whose dependencies are done.
4. For each wave, call delegate_task with one task per group:
   - goal: "Implement task group <n> of OpenSpec change <change>"
   - context: the repository path; the change folder path; the group's task
     text verbatim; the files it touches; its test command; and these rules:
     read proposal.md, design.md and the relevant specs before editing;
     follow AGENTS.md; never edit files under openspec/; run the test
     command until it passes; commit with the message "<change>: group <n>".
   - output_schema: an object with group (integer), tests_passed (boolean),
     files_changed (array of strings) and notes (string); require group
     and tests_passed.
5. When the wave returns, check each result:
   - tests_passed false, schema_valid false or no commits on the worktree
     branch: re-dispatch that group once with the failure output in context,
     or fix it yourself if the fix is a few lines.
   - otherwise merge its worktree branch into the change branch, in group order,
     resolving conflicts yourself.
6. After each wave, run the full build and test commands from AGENTS.md.
   Do not start the next wave while anything is red.
7. Tick the finished tasks in tasks.md and commit.
8. After the last wave, run /openspec-verify-change <change> and report the
   result, every re-dispatch and anything you fixed yourself.
```

Two Hermes behaviours this relies on: a result that misses its `output_schema` still returns the child's raw text with `schema_valid: false`, so work is never lost; and the parent should end its turn while a wave runs, since results arrive between turns ([source](https://hermes-agent.nousresearch.com/docs/user-guide/features/delegation)).

## Repository conventions

Every subagent's system prompt embeds the repository's project context file, in priority order `.hermes.md`, then `AGENTS.md`, then `CLAUDE.md` ([source](https://hermes-agent.nousresearch.com/docs/user-guide/features/delegation)). Keep one `AGENTS.md` at the root and no `.hermes.md`, so Hermes and any other agent read the same rules.

A starting skeleton; the angle-bracket parts are yours to fill once the solution layout exists:

```markdown
# AGENTS.md

## Build and test
- Backend build: <command>
- Backend tests: <command>
- Frontend tests: <command>
- Model validation: <platform CLI validate command>

## Architecture rules
- The application model never references the UI or infrastructure models.
- YAML holds configuration only; loops, branching and algorithms go to C# extensions.
- Data access goes through the query-compiler interface (SqlKata) and Dapper.
- Schema changes are pure SQL scripts under migrations/<dialect>/.

## Dependencies
- Open-source licences only. No commercial packages and no paid tiers.
- Do not add a NuGet or npm package unless the task says so.

## Working rules for agents
- Never edit files under openspec/ unless the task is an OpenSpec task.
- Run the tests for what you changed before reporting done.
- Commit messages: "<change>: group <n>" for delegated work.
```

## Daily loop

One change runs through eight steps, with two human gates (steps 4 and 8).

1. Branch and start Hermes in the repository: `git switch -c change/<name>`, then `hermes`.
2. Optional: `/openspec-explore <idea>` to think the change through with Opus before committing to it.
3. `/openspec-propose <what you want>`. Opus writes `proposal.md`, delta specs, `design.md` and `tasks.md` under `openspec/changes/<name>/`.
4. Review and edit the artifacts, commit them and open a pull request. Nothing gets implemented before you approve.
5. `/karu-apply-delegated <name>`. Watch the workers with Ctrl+T, which shows each child's model, transcript and stop controls.
6. `/openspec-verify-change <name>`, then `/review` for an independent Opus pass over the merged work.
7. Let Opus fix small findings directly; larger ones go back as a new wave.
8. `/openspec-archive-change <name>`, which folds the delta specs into `openspec/specs/`, then merge the pull request.

## Check the setup

Run these once after installing, and again after every Hermes upgrade. An older Hermes release had a reported bug where subagents ignored `delegation.model` ([issue](https://github.com/NousResearch/hermes-agent/issues/12440)), so never assume the pin works.

- [ ] `hermes doctor` passes, and `hermes skills list` shows the `openspec-*` skills and `karu-apply-delegated`.
- [ ] Ask Hermes to delegate a trivial task, such as reporting `dotnet --version`. In the Ctrl+T roster, the child shows `claude-sonnet-5-5`.
- [ ] The child's result carries a `worktree` entry with its branch, and Hermes prunes the worktree when nothing was committed.
- [ ] Run one tiny change end to end with the daily loop before using it for real work.
- [ ] On claude.ai, Settings → Usage shows how much of your 5-hour and weekly Pro limits a delegated change used.

Cost controls, in the order to reach for them:

- `delegation.max_concurrent_children` caps parallel workers; keep it at 1 on Pro.
- `delegation.max_iterations` caps each child's turns; a child that hits it returns `truncated: true`.
- `delegation.child_timeout_seconds` adds an inactivity cap, off by default.
- `/stop` ends the session's running background children and returns their partial results.

## Optional: escalate hard task groups to Opus

If some task groups need Opus, the official `advanced-delegation` plugin lets the planner pick a named route per task. It needs Hermes 0.22.5 or newer ([source](https://hermes-agent.nousresearch.com/docs/plugins/advanced-delegation)).

```bash
hermes plugins install advanced-delegation
hermes delegation config      # or edit config.yaml as below
```

```yaml
delegation:
  backend: model_map
  backends:
    model_map:
      options:
        - name: implement
          description: "Default for task groups: code, tests, refactors."
          provider: anthropic
          model: claude-sonnet-5-5
        - name: hard
          description: "Only for groups tasks.md marks as hard: tricky algorithms, concurrency, security."
          provider: anthropic
          model: claude-opus-5-5
      default: implement
```

While this backend is active, `delegation.model` no longer applies; the routes decide. The model sees only route names and descriptions, each result reports the route and model it actually ran on, and route changes take effect from the next session. To use it, add a tasks rule such as "mark a group as hard only when it needs Opus", and have the apply skill pass `option: hard` for those groups.

## Sources

- [Hermes Agent: subagent delegation](https://hermes-agent.nousresearch.com/docs/user-guide/features/delegation)
- [Hermes Agent: advanced-delegation plugin](https://hermes-agent.nousresearch.com/docs/plugins/advanced-delegation)
- [Hermes Agent install guide](https://hermesatlas.com/guide/install/)
- [Hermes Agent issue 12440: delegation model ignored](https://github.com/NousResearch/hermes-agent/issues/12440)
- [OpenSpec: supported tools](https://raw.githubusercontent.com/Fission-AI/OpenSpec/e062b9572be933564ba3899d059377dfa1393e32/docs/supported-tools.md)
- [OpenSpec: project config](https://openspec.dev/docs/opsx)
- [OpenSpec overview and requirements](https://agentic-ai.readthedocs.io/en/latest/Standards/openspec/)
- [Netlify: Angular 22 support and Node.js minimum](https://www.netlify.com/changelog/2026-06-01-support-for-angular-v22/)
