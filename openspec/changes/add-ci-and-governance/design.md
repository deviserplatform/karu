# Design: add-ci-and-governance

## Context

See proposal.md for motivation and the five delta specs for observable behaviour. This is Phase 5.3 (docs/design/karu-phase-5-plan.md). The design plan's "Traceability and tooling" section asks for review, ownership, agent identity, editor support, CI and an agent guide. The runtime commit stamp (model-traceability) is already built.

Observed seams:
- `src/Karu.Cli/Program.cs` dispatches by hand. `migrations` only accepts `add` (`args[1] == "add"`, 3 or 4 args). `LoadModel` builds the metamodel without loading extensions and prints diagnostics to stderr. `Usage` is a raw string that CliTests (`migrations add <folder> [name]`) and UiCommandTests assert by substring.
- `src/Karu.Data/Migrations`:
  - `ModelSnapshot.From(entities)` gives the snapshot, and `ToJson()` its exact text.
  - `ModelSnapshot.Load` throws `SnapshotFormatException` for another format version.
  - `ScriptFiles.List(dir)` lists `NNNN_name.sql` files in number order.
  - `ScriptWriter.PlanAll` checks name alignment only as a precondition of writing.
  - `SnapshotDiff.Compare` returns only `Unsupported` lines when anything is refused (an entity removed, a table renamed), and hides every other difference. So it cannot be the check's reporter by itself.
  - `AlterDiff` pairs renames through `renamedFrom` with its candidate rules (plain fields and value-object parts).
  - `ReviewPlaceholder.Find(text)` returns the lines of `karu_review(` calls outside comments.
  - `MigrationStatus.Check` compares snapshot text, but only at runtime startup.
- The snapshot carries unique and reference flags, so index changes are visible as column attribute changes. No separate index list is needed.
- `DataSources.Probes(model)` gives the declared dialects and opens no connection: SQLite runs on `:memory:` and PostgreSQL has no connection string.
- `.github/workflows/sdk-consumers.yml` pins `actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1` and `actions/setup-dotnet@a98b56852c35b8e3190ac28c8c2271da59106c68 # v6.0.0`. It uses `UseSharedCompilation=false` and `dotnet build-server shutdown`.
- `web/e2e/serve.sh` builds the CLI, runtime, dev identity server and both sample extension projects, then starts three processes on ports 5180, 5181 and 5190. `web/playwright.config.ts` has `workers: 1`, no retries, and a `.pw-libs` fallback for local WSL.
- `karu validate` prints `file:line:col: error|warning KARUnnn: message` with the file relative to the model root. `karu test` needs prebuilt extension output; `dotnet build Karu.slnx` builds the sample extension projects.
- `Directory.Build.props` (net10.0, nullable, implicit usings, TreatWarningsAsErrors) also applies to file-based apps under `tools/`. A file-based app defaults to `PublishAot=true`, which turns AOT/trim analyzer warnings (for example on `JsonSerializer` generics) into errors.
- Licence inventory taken while planning (read-only, this host, after the current restore and `npm ci`):
  - NuGet: 143 packages over 39 projects (the solution plus referenced fixture projects). 136 declare an SPDX expression (MIT 99, Apache-2.0 31, BSD-3-Clause 5, PostgreSQL 1); 7 have only a `licenseUrl`.
  - npm: 255 packages, all with a string `license`. The ids outside the requested list are MPL-2.0 (lightningcss ×2 versions, plus its linux-x64-gnu binary), CC-BY-4.0 (caniuse-lite) and BlueOak-1.0.0 (lru-cache). `(Apache-2.0 AND BSD-3-Clause)` (@bufbuild/protobuf) passes by expression.
- `gh` is not installed on this host. The `actions/setup-node` SHA was looked up through the GitHub REST API: `git/ref/tags/v7.1.0` gives commit `949feb2413d6458794dcd2491c4babbbce0c15c1`, a lightweight tag that points straight at the commit. v7.1.0 was released 2026-10-08 and is the latest. The checkout and setup-dotnet SHAs above were re-verified the same way.

## Goals / Non-Goals

Goals:
- One workflow that fails on any broken build, test, model, migration, browser test, licence or agent trailer.
- Read-only checks that are usable locally and named in the agent guide.
- An app repository kit that the sample proves.
- Every wave stays green.

Non-goals:
- Switching on branch protection (a manual GitHub setting).
- Publishing a `karu` dotnet tool or a schema package for standalone app repositories.
- Uploading Playwright reports as artifacts, Dependabot, CodeQL, signing commits, and verifying that a `Requested-by:` person exists.
- Changing `sdk-consumers.yml`, model keywords, the sample's model, migrations or snapshot.
- Changing the Hermes delegated-apply skill's commit identity (open question 2).
- New packages.

## Decisions

### D1. Choices taken after an unanswered clarification (please review)

The planning clarification timed out. Each item below uses the recommended option; the rejected alternative is noted.
1. `migrations check` also fails on unreplaced `karu_review(` placeholders in any declared dialect (spec "Check refuses unreplaced placeholders"). This goes beyond the two conditions requested. CI's `karu test` migrates SQLite only, so a placeholder left in a PostgreSQL script would otherwise reach main. It is a separate requirement and a separate task (1.3), so it can be dropped cleanly. Rejected: listing it as an open question.
2. Microsoft.NETCore.Platforms 1.1.0 gets a named exception. Its nuspec has only `licenseUrl` http://go.microsoft.com/fwlink/?LinkId=329770, the old Microsoft .NET Library terms. It comes in through NETStandard.Library 2.0.3, which the netstandard2.0 source generator needs. It is build-time only and holds only `runtime.json`. Rejected: removing it in this change, which means reworking the generator's target or implicit references.
3. Non-listed npm licences are named per-package exceptions, so the SPDX id list stays exactly as requested. Rejected: adding MPL-2.0, CC-BY-4.0 and BlueOak-1.0.0 as allowed ids, which would let any future package under them in silently.
4. The CI PostgreSQL service uses `postgres:17` (Debian, glibc). It exposes the collation and NULL-order hazards that the local `postgres:17-alpine` (musl, bytewise sort) hides. Rejected: matching the local Alpine image. Risk: the first CI run may expose a real parity bug (see Risks).
5. Hermes commits as `Hermes (agent) <hermes@agents.karu.invalid>`. The `.invalid` TLD is reserved, so the address can never belong to a real person or a GitHub account. Rejected: `hermes-agent@users.noreply.github.com`.

Decided without asking (low stakes):
- CI Playwright: `retries: process.env.CI ? 1 : 0` and `forbidOnly: !!process.env.CI`, the phase plan's "one retry at most in CI".
- Job ids double as check names.
- The trailer check is a C# file-based app like the licence check.

### D2. `karu migrations check`: what it compares

New `src/Karu.Data/Migrations/MigrationCheck.cs`: `public static MigrationCheckResult Check(IReadOnlyList<IDialectProvider> declared, string migrationsDir, ModelSnapshot current)`. It returns ordered `Differences` (strings) and touches no database. `Program.MigrationsCheck` calls `LoadModel` (model errors exit 1, as in `migrations add`), then `DataSources.Probes(model)` (disposed afterwards), then `Check`. It runs these sections in order, and every section runs even when an earlier one found differences:

1. **Snapshot file.**
   - A missing file counts as `ModelSnapshot.Empty`.
   - A `SnapshotFormatException` is reported with its existing text, and section 2 is skipped.
   - Invalid JSON or a missing property gives `migrations/model-snapshot.json is not a valid snapshot: <message>`, and section 2 is skipped.
2. **Model against snapshot.** Snapshot-level comparison, not `SnapshotDiff` (see Context):
   - Tables are matched by `entity`.
   - New entity: `<Entity>: entity added`.
   - Missing entity: `<Entity>: entity removed`.
   - Same entity with another table: `<Entity>: table renamed from <old> to <new>`.
   - Columns are matched by name, platform columns included. An added column whose current field (or value part) declares `renamedFrom` naming a removed old column is reported once as `<Entity>.<field>: renamed from <old>`, plus any attribute changes. Pairing uses `AlterDiff`'s candidate rules, extracted from its loop into a public static `AlterDiff.RenameCandidates(field, part)` (part null for plain fields; parameter types follow the current loop variables) and used by both callers. Do not duplicate the rules. `AlterDiff`'s output must not change; the existing alter-migration goldens prove that.
   - Remaining columns: `<Entity>.<column>: field added`, `<Entity>.<column>: field removed`, or `<Entity>.<column>: <attr> changed from <a> to <b>` (one line per attribute; attributes are `type`, `required`, `unique`, `precision`, `scale`, `reference`, `owner`).
   - Column names are the snapshot's storage names; value parts read like `billing.city`, as stored (`FieldDef.StorageName`; decided during apply, the earlier `address_street` example did not match the snapshot).
   - When no line was produced but `current.ToJson()` differs from the file text (CRLF normalised to LF, as `MigrationStatus` does), report `migrations/model-snapshot.json is not in the form karu migrations add writes (order or formatting); regenerate it`. A column order change is reported this way too.
   - When section 2 produced any line, end it with the hint line `run karu migrations add <folder> to write the migration and snapshot`.
3. **Dialect alignment by number.** Only distinct declared dialects are used; folders of undeclared dialects are ignored. For each dialect, `ScriptFiles.List(migrations/<dialect>)`. For every number in the union, in ascending order:
   - A dialect with two scripts of that number: `<dialect>: two scripts numbered <NNNN>: <a>, <b>`.
   - A dialect with none: `<dialect>: no script numbered <NNNN> (<other>: <name>)`.
   - Names that differ: `<NNNN>: <dialect1> has <name1>, <dialect2> has <name2>`.
   - Numbers are printed with `D4`. The snapshot holds tables but every declared folder is empty: `the snapshot lists tables but migrations/<dialect>/ holds no script` per dialect.
4. **Placeholders.** For every script of every declared dialect, `ReviewPlaceholder.Find(File.ReadAllText(path))`. Non-empty: `<dialect>/<file>: karu_review placeholder on line(s) <n, m>; replace each call with SQL`.

Output: on differences, `migrations differ from the model:` on stderr, then each line indented two spaces, then exit 1. Otherwise stdout `migrations match the model`, exit 0.

The check never writes: no `ScriptWriter.Write*`, no `Directory.CreateDirectory`, no `DataSources.Select`, and no reading of `KARU_DATASOURCE` or `KARU_DATABASE`. It catches the same exception set as `MigrationsAdd` (`ArgumentException`, `FormatException`, `JsonException`, `IOException`) and reports exit 1.

Rejected: reusing `SnapshotDiff` alone, which hides everything behind one refused change, and comparing JSON text only, which names nothing.

### D3. CLI dispatch and usage

Add `case "migrations" when args.Length == 3 && args[1] == "check": return MigrationsCheck(args[2], io);` before the `default` arm. Any other `migrations check` shape, such as an extra argument, falls through to the usage error (exit 2). Insert this usage line after `migrations add`:

    migrations check <folder>                                   Exit 1 naming each difference between the model, its snapshot and every declared dialect's scripts; writes nothing

Keep the existing alignment of the description column. Update the class summary comment. Existing usage substring tests keep passing.

### D4. CI workflow (`.github/workflows/ci.yml`)

Workflow-level settings:
- `name: CI`.
- `on: { push: , pull_request: }`.
- `permissions: contents: read`.
- `defaults: run: shell: bash` (GitHub runs it as `bash --noprofile --norc -eo pipefail {0}`).
- No `concurrency` block.
- Every checkout sets `persist-credentials: false`.

Actions:

| Action | Pin | Source |
| --- | --- | --- |
| actions/checkout | `3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1` | sdk-consumers.yml |
| actions/setup-dotnet | `a98b56852c35b8e3190ac28c8c2271da59106c68 # v6.0.0` | sdk-consumers.yml (v6.1.0 exists; kept equal on purpose) |
| actions/setup-node | `949feb2413d6458794dcd2491c4babbbce0c15c1 # v7.1.0` | GitHub API `repos/actions/setup-node/git/ref/tags/v7.1.0`, a commit object |

The apply child re-checks the setup-node SHA with `gh api repos/actions/setup-node/git/ref/tags/v7.1.0` when `gh` is available, or with curl on the same REST path. If the ref is an annotated tag object, it dereferences that object to its commit.

setup-dotnet uses `dotnet-version: 10.0.x`, as sdk-consumers does. setup-node uses `node-version: 24`, `cache: npm` and `cache-dependency-path: web/package-lock.json`.

Jobs, all `runs-on: ubuntu-latest`, with `name` equal to the id:

- **backend** (`timeout-minutes: 40`).
  - Service `postgres: { image: postgres:17, env: POSTGRES_USER/PASSWORD/DB = karu, ports: ["5432:5432"], options: --health-cmd "pg_isready -U karu" --health-interval 5s --health-timeout 5s --health-retries 20 }`.
  - Job env `KARU_TEST_POSTGRES: Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu`. The password is a throwaway for that service container, not a secret (comment in the file).
  - Steps: checkout, setup-dotnet, `dotnet restore Karu.slnx`, `dotnet build-server shutdown`, `dotnet build Karu.slnx --no-restore -p:UseSharedCompilation=false`, `dotnet test Karu.slnx --no-build`.
- **sample** (`timeout-minutes: 20`).
  - Steps: checkout, setup-dotnet, restore, `dotnet build Karu.slnx --no-restore -p:UseSharedCompilation=false`.
  - Then three steps: `dotnet run --no-build --project src/Karu.Cli -- validate samples/backoffice`, `... -- migrations check samples/backoffice` and `... -- test samples/backoffice`.
- **web** (`timeout-minutes: 30`).
  - Steps: checkout, setup-dotnet (serve.sh builds .NET projects), setup-node.
  - Then, each step with `working-directory: web`: `npm ci`, `npm run build`, `npx playwright install --with-deps chromium`, `npx playwright test`. GitHub sets `CI=true`.
- **licences** (`timeout-minutes: 15`).
  - Steps: checkout, setup-dotnet, setup-node, `dotnet restore Karu.slnx`, `npm ci --ignore-scripts` (working-directory web; optional platform packages still install), `dotnet run tools/licence-check.cs`.
- **agent-trailers** (`timeout-minutes: 10`, `if: github.event_name == 'pull_request'`).
  - Checkout with `ref: ${{ github.event.pull_request.head.sha }}`, `fetch-depth: 0`, `persist-credentials: false`. Then setup-dotnet.
  - Step env `BASE_SHA: ${{ github.event.pull_request.base.sha }}`, `HEAD_SHA: ${{ github.event.pull_request.head.sha }}`; run `dotnet run tools/agent-trailer-check.cs -- "$BASE_SHA" "$HEAD_SHA"`.
  - The range comes from the pull request event on every run, never from `github.event.before`, so a force push is rechecked over the whole range.

`web/playwright.config.ts` adds `retries: process.env['CI'] ? 1 : 0` and `forbidOnly: !!process.env['CI']`. Nothing else changes; the `.pw-libs` block stays and does nothing on the runner.

Tests (`tests/Karu.Tools.Tests/WorkflowTests.cs`) parse `ci.yml` with YamlDotNet's representation model, reached through a ProjectReference to `src/Karu.Model` (no new package). They assert every continuous-integration scenario, including the pin regex `^[\w.-]+/[\w.-]+@[0-9a-f]{40} # v\d+(\.\d+)*$` on the raw `uses:` lines, SHA equality with sdk-consumers.yml, and the Playwright config strings. The test also pins sdk-consumers.yml by SHA-256 of its current bytes. CI itself is proved on the pull request (integration group).

### D5. Licence check (`tools/licence-check.cs`)

A .NET 10 file-based app. Directives: `#:property PublishAot=false` (keeps reflection-free code free of AOT-analyzer errors under TreatWarningsAsErrors) and no `#:package`. Use only BCL APIs: `JsonDocument`, `XDocument`, `Directory` and `File`. Arguments: `[--root <dir>]` (default: current directory) and `[--allow <file>]` (default: `<root>/tools/licences.allow.txt`). Exit codes: 0 pass, 1 any failure (also allow-list, restore and install errors), 2 usage.

Allow list (spec "Allow list format"): plain lines are SPDX ids. Exception lines are `exception: <eco> | <name> | <licence> | <reason>`, each field trimmed, with the reason required. The line number is reported for format errors.

NuGet:
- Read `<root>/Karu.slnx` (`Project/@Path`).
- For each project directory, read `obj/project.assets.json`.
- Queue every `libraries` entry of `type: project` (its `path` is relative to the project directory) and visit each project once.
- Collect every `type: package` entry as `Name/Version` from the key, deduplicated.
- Find `<packageFolder>/<library.path>/*.nuspec` across `packageFolders`.
- Reported licence: `<license type="expression">` gives its text; `type="file"` gives `file:<path>`; `<licenseUrl>` alone gives `url:<url>`; nothing gives `none`. When an expression exists, the deprecation URL is ignored.

npm:
- Walk `<root>/web/node_modules`. Skip entries whose name starts with `.` (`.bin`, `.package-lock.json`, `.cache`). An `@scope` directory holds packages.
- A package directory with `package.json` is checked, then its own `node_modules` is walked, at any depth. Symlinks are checked but not followed.
- `license` as a string is the reported licence.
- Legacy forms: `license: { type }` gives the type; `licenses: [{type}...]` gives the types joined with ` AND ` (conservative). Absent gives `none`.
- Packages are deduplicated by name and version.

Expression evaluation:
- Tokens are ids, `AND`, `OR`, `WITH` and parentheses. `AND` binds tighter than `OR`.
- Ids are compared ordinal-ignore-case. An `X WITH Y` term must be listed whole.
- An expression that cannot be parsed fails unless an exception matches it.
- An exception matches on ecosystem plus ordinal package name plus exact reported licence string.

Output:
- One sorted line per failure: `nuget Microsoft.NETCore.Platforms 1.1.0: licence 'url:http://go.microsoft.com/fwlink/?LinkId=329770' is not allowed`.
- Then `licence check failed: <n> package(s)`.
- On success: `licence check passed: <x> NuGet and <y> npm packages`.
- An unused exception prints `warning: exception for <eco> <name> matched no package` and does not fail.

### D6. Licence exceptions this tree needs

The SPDX ids are exactly MIT, Apache-2.0, BSD-2-Clause, BSD-3-Clause, ISC, 0BSD and PostgreSQL. Exceptions (`tools/licences.allow.txt`, reasons shortened here):

| Eco | Package | Reported licence | Reason |
| --- | --- | --- | --- |
| nuget | Microsoft.NETCore.Platforms | url:http://go.microsoft.com/fwlink/?LinkId=329770 | D1.2, please review: build-time only, via NETStandard.Library 2.0.3 for the netstandard2.0 source generator; holds only runtime.json; old .NET Library terms URL |
| nuget | NETStandard.Library | url:https://github.com/dotnet/standard/blob/master/LICENSE.TXT | MIT at that URL; pre-SPDX nuspec; implicit for the netstandard2.0 generator |
| nuget | System.Buffers | url:https://github.com/dotnet/corefx/blob/master/LICENSE.TXT | MIT (dotnet/corefx); pre-SPDX nuspec; generator dependency |
| nuget | System.Memory | (same URL) | same |
| nuget | System.Numerics.Vectors | (same URL) | same |
| nuget | System.Threading.Tasks.Extensions | (same URL) | same |
| nuget | xunit.abstractions | url:https://raw.githubusercontent.com/xunit/xunit/master/license.txt | Apache-2.0 per the xunit repository; pre-SPDX nuspec; test projects only |
| npm | lightningcss | MPL-2.0 | CSS compiler used at build time by @tailwindcss/node and vite; file-level copyleft, not bundled into dist |
| npm | lightningcss-linux-x64-gnu | MPL-2.0 | native binary of lightningcss for the Linux CI runner and WSL |
| npm | caniuse-lite | CC-BY-4.0 | browser-support data read by browserslist at build time; attribution licence for data |
| npm | lru-cache | BlueOak-1.0.0 | permissive OSI-approved licence; @angular/cli dependency (hosted-git-info) |

Exceptions are version-free, so updates pass while the reported licence stays the same. A licence change fails and forces a new review. Other platforms' lightningcss binaries (for example `lightningcss-win32-x64-msvc`) are not listed: CI and this host are linux-x64, and a Windows developer would see the failure locally. If the apply run finds any other failing package, the child reports it to the parent instead of adding an exception; the user approves exceptions.

### D7. Agent trailer check (`tools/agent-trailer-check.cs`)

A file-based app like D5 (`#:property PublishAot=false`). Arguments: `<base> <head> [--authors <file>]`; the default list is `.github/agent-authors.txt` under the current directory.
- Resolve both revisions with `git rev-parse --verify <rev>^{commit}`; failure exits 1 with `cannot resolve revision '<rev>'`.
- List the commits with `git log --format=%H%x1f%ae%x1f%s%x1f%(trailers:key=Requested-by,valueonly,separator=%x1d)%x1e <base>..<head>`. This includes merges: no `--no-merges` and no `--first-parent`.
- Git's own trailer parser decides what a trailer is: the last paragraph, in `Key: value` form. A value counts when it is non-empty after trimming.
- Authors are compared ordinal-ignore-case after trimming. Only the author email counts; the committer is ignored.
- Each failure prints `<sha> <email> "<subject>": agent commit without a Requested-by: trailer`. Exit 1 when any commit failed, else print `checked <n> commit(s), <m> by agents` and exit 0.
- Git runs through `ProcessStartInfo.ArgumentList` (no shell). A non-zero git exit is a failure that prints git's stderr.

`.github/agent-authors.txt`: a header comment explaining the rule, then `hermes@agents.karu.invalid`.

### D8. Tools test project

New `tests/Karu.Tools.Tests` (net10.0 through Directory.Build.props). It uses the same `Microsoft.NET.Test.Sdk` 18.11.0, `xunit` 2.9.3 and `xunit.runner.visualstudio` 3.1.5 as the other test projects, plus a ProjectReference to `src/Karu.Model` for YamlDotNet. It is added to `Karu.slnx` under `/tests/`.
- Tests run the tools as processes: `dotnet run --file <repo>/tools/<tool>.cs -- ...` through `DOTNET_HOST_PATH`, as in `ScenarioFixture`, with a 3-minute timeout and captured output.
- One `[Collection("tools")]` collection with `DisableParallelization = true` serialises the runs, so file-based builds of the same file never race. The first run builds the app and later runs reuse its cache.
- Fixtures are generated under a temp directory per test:
  - licence check: `Karu.slnx`, a project folder with `obj/project.assets.json` whose `packageFolders` point to a fake cache holding `.nuspec` files, and `web/node_modules` trees, with `--root` and `--allow`;
  - trailer check: a `git init` repository with commits made through `GIT_AUTHOR_*` variables and `-c commit.gpgsign=false`.
- Each test cleans up its temp folder.
- A repository test runs the real licence check on the repository root and requires exit 0. It is skipped with a message when `web/node_modules` is absent, using a `FactAttribute` subclass that sets `Skip`: xunit 2.9.3 has no `Assert.Skip`. The skip is a new skip, allowed only for that reason, and CI's licences job runs the real check anyway.

### D9. App repository kit (samples/backoffice)

The schema paths in `.vscode/settings.json` are relative to the sample folder, which is the VS Code workspace (`../../schemas/<file>`), as in the spike:

| Schema | Globs |
| --- | --- |
| manifest.schema.json | `**/app.yaml` (as the spec; decided during apply) |
| app.schema.json | `**/*.app.yaml` |
| ui.schema.json | `**/*.ui.yaml` |
| scenarios.schema.json | `**/*.scenarios.yaml` |
| connectors / datasources / identity / jobs / notifications .schema.json | `infra/connectors.yaml`, `infra/datasources.yaml`, `infra/identity.yaml`, `infra/jobs.yaml`, `infra/notifications.yaml` |

Further settings:
- `yaml.yamlVersion: "1.2"`.
- `yaml.validate`, `yaml.completion` and `yaml.hover` set to true.
- `yaml.schemaStore.enable` and `yaml.kubernetesCRDStore.enable` set to false.
- `files.exclude` hides `**/bin`, `**/obj` and `data`.
- A comment says that a standalone app repository points these paths at its copy of the platform `schemas/`.

`extensions.json` recommends exactly `["redhat.vscode-yaml"]`. `tasks.json`:
- One task, `Karu: validate model`: `type: process`, `command: dotnet`, `args: ["run", "--project", "${workspaceFolder}/../../src/Karu.Cli", "--", "validate", "${workspaceFolder}"]`.
- The default build group, and the Linux PATH env from the spike.
- `problemMatcher`: owner/source `karu`, `fileLocation: ["relative", "${workspaceFolder}"]`, regexp `^(.+):(\d+):(\d+): (error|warning) (KARU\d+): (.*)$`.

`AGENTS.md` (an app-repository guide, under ~120 lines). Sections:
- Layout: `app.yaml`, `features/<f>/<f>.app.yaml|ui.yaml|scenarios.yaml|*.sql`, `infra/*.yaml`, `themes/<name>/theme.css`, `extensions/<Project>`, `migrations/<dialect>/` and `model-snapshot.json`, git-ignored `data/`.
- Ownership: the CODEOWNERS roles.
- Naming: lowercase feature folders, PascalCase entities and pages, lowercase-first fields, references by qualified name (ADR-0015).
- Commands, written as `karu <cmd> .` from the app root, with a note that in the Karu platform repository `karu` means `dotnet run --project src/Karu.Cli --` and the folder is `samples/backoffice`: `validate`, `test`, `migrations add [name]`, `migrations check`, `migrate`.
- The rule: never hand-edit a generated migration unless the commit message says so and why; replacing `karu_review(...)` placeholders is the expected review edit and is also named in the commit message.
- Commit trailers.
- Agent identity (D10).

It repeats the platform rules it relies on (YAML holds configuration only, logic goes in C# extensions, migrations are pure SQL), so it does not contradict the root AGENTS.md or ADR-0006/0011/0017.

`CODEOWNERS.example`: a header comment (copy to `.github/CODEOWNERS`, replace the teams), then `/features/ @your-org/business-analysts`, `/themes/ @your-org/designers`, `/extensions/ @your-org/developers` and `/migrations/ @your-org/developers`.

Tests: `tests/Karu.Cli.Tests/AppRepositoryKitTests.cs` (new). JSONC is read with `JsonCommentHandling.Skip` and `AllowTrailingCommas`; globs go through a small regex conversion in the test. The expected schema per file is the table above. The problem-matcher check runs `Program.Run(["validate", copy])` on a temp copy with a misspelled feature. The guide is checked as in the spec. The loader never enumerates sample root files (only `features/`, `infra/`, `themes/` and `extensions/`), so the kit cannot change model output. A test compares validate output with and without the kit on temp copies.

### D10. Agent identity and docs

The guide's "Agent identity" section shows, for Hermes:

    GIT_AUTHOR_NAME="Hermes (agent)" GIT_AUTHOR_EMAIL=hermes@agents.karu.invalid \
    GIT_COMMITTER_NAME="Hermes (agent)" GIT_COMMITTER_EMAIL=hermes@agents.karu.invalid \
    git commit -m "<message>" --trailer "Requested-by: <name> <email>"

It also shows the equivalent `git -c user.name=... -c user.email=...` form. It says never to run `git config --global` for the agent identity, that `.github/agent-authors.txt` must list the email, and that human commits need no trailer. A new agent adds its email in the same pull request as its first commit.

Root README, Tests section: add `tests/Karu.Tools.Tests` to the project table, a `migrations check` line in the Quickstart (step 2b), and a short "Licences" line (`dotnet run tools/licence-check.cs`). Add a "Branch protection" section with the settings for `main`:
- Require a pull request with 1 approving review, and dismiss stale approvals.
- Require the status checks `backend`, `sample`, `web`, `licences` and `agent-trailers`, with the branch up to date.
- Block force pushes and deletion.
- Optionally require review from Code Owners once `.github/CODEOWNERS` exists.

ADR amendments, as "More Information" bullets only:
- ADR-0006: `migrations check`.
- ADR-0011: the kit is shipped in samples/backoffice; the manual VS Code check is still pending.
- ADR-0017: CI runs scenarios and Playwright; remove "CI/app-kit integration ... remain follow-up work" from the follow-up list.
- ADR-0020: CI enforces criterion 3's audit trail.

Design plan "Traceability and tooling" and phase-5 plan stage 5.3: one status line each.

### D11. Regression-gate baseline

Gate B with `KARU_TEST_POSTGRES` must show PostgreSQL tests executing. The only permitted backend skips:
- the two pinned `ApprovalCancellationTests.Reentry_after_out_of_band_exit_replaces_the_stale_pending_run_instead_of_failing` skips (SQLite and PostgreSQL), carried over from add-scenario-tests D11;
- the D8 repository licence test, only when `web/node_modules` is absent. Gate B is run after `npm ci`, so it executes.

### D12. Groups and waves

Groups and dependencies:
1. Migrations check: Karu.Data, CLI, ADR-0006.
2. Licence check: tools/, the new tools test project, Karu.slnx.
3. App repository kit (after 1): sample kit files, Cli test, ADR-0011. It comes after 1 because its guide test runs `migrations check`.
4. Agent trailer check and docs (after 2 and 3): the trailer tool, author list, tools tests, the guide's agent identity section, README.
5. CI workflow (after 1, 2 and 4): ci.yml, playwright config, workflow and README branch-protection tests, ADR-0017/0020 and plan status lines.
6. Integration only.

Waves:
- Wave 1: groups 1 and 2, with disjoint files.
- Wave 2: group 3.
- Wave 3: group 4.
- Wave 4: group 5.
- Wave 5: group 6.

Files shared across waves (never within one wave):
- `samples/backoffice/AGENTS.md`: group 3, then group 4 adds the identity section.
- `tools/README.md`: group 2, then group 4.
- `README.md`: group 4; group 5 only reads it in tests.

## Risks / Trade-offs

- [The first CI run on `postgres:17` glibc fails a parity test that Alpine hid] → That is the point of D1.4. Fix it as a small separate change (or a fix wave) rather than switching images silently. The integration group records the first PR run.
- [Playwright on the hosted runner is slow or flaky (3 processes, 2 viewports)] → `--with-deps` chromium only, one retry in CI, a 30-minute timeout, and no artifact upload (follow-up).
- [The licence check misses packages: fixture projects built at test time, copied extension projects, optional npm packages for other platforms] → Solution plus referenced projects are covered. Test-time copies use the same package set as their sources. Other-platform binaries are documented in D6.
- [Version-free exceptions hide a newly added package under the same name] → Names are exact. A different package needs its own line.
- [Trailer check on forks: the head SHA is only fetched through `ref:`] → `actions/checkout` with `ref: head.sha` fetches the PR head, and `fetch-depth: 0` brings the base.
- [The trailer check trusts the author email (anyone can set it)] → It enforces the convention, not authentication. Branch protection plus review is the control. Commit signing is out of scope.
- [The throwaway DB password in the workflow trips the review focus "secrets in the workflow"] → It is a literal for an ephemeral service container reachable only inside the job, with a comment saying so. No `secrets.` is used.
- [File-based apps inherit Directory.Build.props; future props (for example a package reference) would leak into tools] → Tests run the tools, so a break shows up in gate B.
- [A placeholder failure blocks a PR that deliberately commits generated scripts before review] → Intended: review happens before merge. The author can push the reviewed script to the same PR.

## Migration Plan

Planning only now. During apply, wave 1 adds the command and the licence tool, wave 2 the kit, and wave 3 the trailer tool, the guide's identity section and the README. Wave 4 adds the workflow last, so nothing enforces checks before they exist.

After merge, the owner switches on branch protection by hand from the README. From then on, Hermes commits under its own identity with `Requested-by:`. Commits made before this change are not rewritten; only pull request ranges are checked.

Rollback: delete ci.yml (sdk-consumers.yml is untouched) and the tools. The CLI command is additive.

## Open Questions

1. Standalone app repositories have no `karu` binary or schema package. The kit's `../../schemas` paths and the guide's `karu` commands work in this platform repository. Packaging (a dotnet tool, `karu schemas <dir>`) is a later change.
2. The Hermes delegated-apply workflow (`.hermes/skills/karu-apply-delegated`) still commits worker groups under the user's configured identity. Switching it to `Hermes (agent)` with `Requested-by:` is a skill change outside this repository change. Decide before the first agent PR after merge.
3. `spikes/yaml-validator/VSCODE-CHECK.md` names spike paths. The phase plan's verify step runs it against `samples/backoffice`; the step-to-file mapping is done by hand at verify time and recorded in ADR-0011 afterwards.
4. Digest-pinning the `postgres:17` image and uploading Playwright reports on failure are deferred (no Dependabot yet).
