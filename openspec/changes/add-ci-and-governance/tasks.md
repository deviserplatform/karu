# Tasks: add-ci-and-governance

## Dependency overview

    wave 1:  1 karu migrations check (no dependency)
             2 Licence check and the tools test project (no dependency)
    wave 2:  3 App repository kit (after 1)
    wave 3:  4 Agent trailer check and docs (after 2, 3)
    wave 4:  5 CI workflow (after 1, 2, 4)
    wave 5:  6 Integration only (after 5)

Groups 1 and 2 own disjoint files and test projects:
- Group 1: Karu.Data migrations, the CLI, Karu.Data.Tests and Karu.Cli.Tests.
- Group 2: `tools/`, the new `tests/Karu.Tools.Tests` and `Karu.slnx`.

Files that later waves extend:
- `samples/backoffice/AGENTS.md`: group 3, then group 4.
- `tools/README.md`: group 2, then group 4.
- `README.md`: group 4 only. Group 5 reads it in a test.

If a group needs a file listed for another group, it reports the dependency to the parent instead of editing that file.

Shared rules:
- Read AGENTS.md, proposal.md, design.md and the five delta specs (schema-migrations, continuous-integration, licence-check, app-repository-kit, agent-commits) before starting.
- This proposal authorises no implementation. Apply only after a separate user request. During delegated apply, do not edit `openspec/`, and commit as `add-ci-and-governance: group <n>`.
- No new NuGet or npm package and no version change. A new test project may use only the package versions the other test projects use (design D8). A ProjectReference to existing code is allowed.
- No model change of any kind: no app/UI/infra keyword, schema file, sample model YAML, migration script or snapshot. `.github/workflows/sdk-consumers.yml` stays byte-identical.
- Licence exceptions are exactly design D6. If the check finds another failing package, stop and report it; do not add an exception.
- Backend gate B, from the repository root:

      export PATH=$HOME/.dotnet:$PATH && : "${KARU_TEST_POSTGRES:?Set KARU_TEST_POSTGRES to the dev PostgreSQL connection string}" && dotnet build Karu.slnx && dotnet test Karu.slnx

  - Start `podman start karu-postgres` first (src/Karu.Runtime/README.md). Set the variable without printing credentials.
  - Run `(cd web && npm ci)` before B, so the repository licence test executes.
  - Inspect the full summary. The only permitted skips are the ones in design D11.
- Frontend gate F, from the root: `(cd web && npm ci && npm run build && npx playwright test)`. Only group 5 and the integration group run F.
- On this host, run long builds and tests as tracked background jobs with a log and an `EXIT=` line, with a 600 s budget. Never infer a pass from an unfinished log.
- Keep each group within one Sonnet session (150 turns). Stop and ask for a split rather than leaving a half-tested feature. Each group lands its own tests and docs; group 6 only verifies.

## 1. karu migrations check

Dependencies: none.

Files:
- New `src/Karu.Data/Migrations/MigrationCheck.cs`.
- `src/Karu.Data/Migrations/AlterDiff.cs`: extract only the rename-candidate helper (design D2); behaviour unchanged.
- `src/Karu.Cli/Program.cs`: dispatch, `MigrationsCheck`, usage line, class summary.
- New `tests/Karu.Data.Tests/Migrations/MigrationCheckTests.cs`.
- New `tests/Karu.Cli.Tests/MigrationsCheckCommandTests.cs`. Build its fixtures in temp folders: copy the sample, or write a minimal `Shop` model, run `migrations add` through `Program.Run`, then edit.
- `docs/adr/0006-generated-sql-migrations.md`: one More Information bullet.

Test:

    export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Data.Tests --filter 'FullyQualifiedName~MigrationCheck|FullyQualifiedName~AlterDiff|FullyQualifiedName~ValueObjectMigration|FullyQualifiedName~ChildTableMigration|FullyQualifiedName~SnapshotDiff' && dotnet test tests/Karu.Cli.Tests --filter 'FullyQualifiedName~MigrationsCheckCommand|FullyQualifiedName~CliTests|FullyQualifiedName~UiCommandTests|FullyQualifiedName~MigrationsAlter' && dotnet run --no-build --project src/Karu.Cli -- migrations check samples/backoffice

Then run B.

- [ ] 1.1 Implement design D2 sections 1–2 (snapshot file, model against snapshot) in MigrationCheck. Extract `AlterDiff.RenameCandidates` without changing AlterDiff output. Verify in MigrationCheckTests:
  - every difference line of D2 for added/removed entities, a renamed table, added/removed fields, a `renamedFrom` rename (one line, no added/removed pair), a value-part rename, and each attribute change;
  - several differences at once, including an entity removal;
  - the formatting-only line and the hint line;
  - a missing snapshot with entities;
  - format version 1 and invalid JSON.

  Verify that AlterDiffTests and SnapshotDiffTests stay green unchanged.
- [ ] 1.2 Implement D2 section 3 (alignment by number, distinct declared dialects only, undeclared folders ignored, snapshot-without-scripts). Verify the missing-number, same-number/different-name and duplicate-number lines, the sqlite-only model passing, and the empty-folders-with-tables failure.
- [ ] 1.3 Implement D2 section 4 (placeholders through `ReviewPlaceholder.Find`). This is design D1.1, please review: it is a separate task so it can be dropped. Verify the spec scenarios: the generated `0006_add_ean.sql` with only the SQLite call replaced fails naming the PostgreSQL script and line; with both replaced and the text left in a comment, it passes.
- [ ] 1.4 Wire `migrations check <folder>` into Program.cs with the D3 usage line. Verify in MigrationsCheckCommandTests:
  - the sample exits 0 with `migrations match the model`;
  - every schema-migrations scenario through `Program.Run`;
  - exit 2 plus usage for `--database x.db`, for a missing folder argument and for an extra argument;
  - model errors exit 1 before any comparison;
  - the "writes nothing" scenario: hash every file's bytes and last-write time before and after a failing run, confirm no `data/` folder or `*.db` exists, and confirm that setting `KARU_DATASOURCE` to an unknown name changes nothing.

  Verify that the existing usage substring tests pass.
- [ ] 1.5 Add the ADR-0006 More Information bullet (`migrations check`, what it compares, read-only, used by CI). Run the group test command and B.

## 2. Licence check and the tools test project

Dependencies: none.

Files:
- New `tools/licence-check.cs`.
- New `tools/licences.allow.txt`, with exactly the D6 ids and exceptions, reasons in full.
- New `tools/README.md`: how to run the tool, the allow-list format, how to add an exception with a reason.
- New `tests/Karu.Tools.Tests/Karu.Tools.Tests.csproj`.
- New `ToolRunner.cs` (process helper plus the non-parallel `tools` collection), `LicenceFixture.cs`, `LicenceCheckTests.cs`, `RepositoryLicenceTests.cs` and `NodeModulesFactAttribute.cs`.
- `Karu.slnx`: add the project under `/tests/`.

Test:

    export PATH=$HOME/.dotnet:$PATH && (cd web && npm ci) && dotnet build Karu.slnx && dotnet test tests/Karu.Tools.Tests --filter 'FullyQualifiedName~Licence' && dotnet run tools/licence-check.cs

Then run B.

- [ ] 2.1 Create the tools test project per design D8: the same test package versions as Karu.Data.Tests, a ProjectReference to src/Karu.Model, registered in Karu.slnx. Add ToolRunner, which runs `dotnet run --file <repo>/tools/<name>.cs -- <args>` through `DOTNET_HOST_PATH` with a timeout and captured output, in one collection with parallelisation disabled. Verify with `dotnet build Karu.slnx` and a smoke test that runs a tool with `--help`, or with bad arguments for exit 2.
- [ ] 2.2 Implement the allow-list parser, NuGet discovery and nuspec reading (design D5): solution projects plus referenced projects, transitive packages, the four reported-licence forms, and the missing-assets and missing-nuspec errors. Verify in LicenceCheckTests with generated fixtures:
  - a transitive `GPL-3.0-only` package fails naming nuget, name, version and licence;
  - a URL-only nuspec reports `url:<url>`;
  - a file licence reports `file:<path>`;
  - not-restored and missing-nuspec cases fail with the restore hint;
  - an exception without a reason fails naming its line.
- [ ] 2.3 Implement the npm walk and expression evaluation (D5): scoped and nested packages at any depth, `.`-entries skipped, the root package excluded, legacy forms, deduplication; OR, AND, parentheses, WITH, case-insensitive ids, unparsable expressions. Verify the nested `@s/b` `SSPL-1.0` failure, the missing node_modules hint, the dual and conjunctive passes, the exact-licence exception mismatch (caniuse-lite `CC-BY-SA-4.0`), the unused-exception warning, sorted output and the success counts line.
- [ ] 2.4 Write `tools/licences.allow.txt` (D6) and `tools/README.md`. Verify:
  - RepositoryLicenceTests runs the real check on the repository and requires exit 0. It is a NodeModulesFact, skipped only when `web/node_modules` is absent.
  - A shipped-allow-list test asserts exactly the seven ids and a reason on every exception.
  - `dotnet run tools/licence-check.cs` from the root prints the pass line.

  Report the printed package counts. If any package beyond D6 fails, stop and report it.

## 3. App repository kit

Dependencies: after group 1. The guide's `migrations check` line is run by the test.

Files:
- New `samples/backoffice/.vscode/settings.json`, `extensions.json` and `tasks.json`.
- New `samples/backoffice/AGENTS.md`, without the agent identity section, which group 4 adds. Leave a heading placeholder only if it reads naturally; otherwise group 4 appends the section.
- New `samples/backoffice/CODEOWNERS.example`.
- New `tests/Karu.Cli.Tests/AppRepositoryKitTests.cs`.
- `docs/adr/0011-ba-authoring-vscode.md`: a More Information bullet saying the kit ships in samples/backoffice and the VS Code check is still pending.

Test:

    export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Cli.Tests --filter 'FullyQualifiedName~AppRepositoryKit|FullyQualifiedName~CliTests|FullyQualifiedName~SampleScenario' && dotnet run --no-build --project src/Karu.Cli -- validate samples/backoffice

Then run B.

- [ ] 3.1 Write the three `.vscode` files per design D9. Verify in AppRepositoryKitTests:
  - every sample `.yaml` file (outside bin/obj/data) matches exactly one mapped glob, and that schema is the one in the D9 table;
  - every schema path exists relative to the sample folder;
  - the YAML 1.2, SchemaStore and CRD settings;
  - the extensions list;
  - running the problem-matcher regex over real `validate` output from a temp copy with a misspelled feature yields matching file, line, column, severity, code and message for every diagnostic line.
- [ ] 3.2 Write AGENTS.md (D9 sections: layout, ownership, naming, commands, the generated-migration rule, commit trailers) and CODEOWNERS.example. Verify:
  - every `karu ...` line in the guide's code blocks names a command and argument shape from `Program.Usage`;
  - the `validate .` and `migrations check .` lines, mapped to the sample folder, exit 0 through `Program.Run`;
  - the guide mentions every required folder, the trailer and the hand-edit rule;
  - the CODEOWNERS lines are exactly the four D9 entries.

  Check the guide by hand against the root AGENTS.md and ADR-0006/0011/0015/0017 for contradictions, and note the check in the commit message.
- [ ] 3.3 Prove that the kit does not affect the model: `validate` output on temp copies of the sample with and without the kit files is identical, and SampleScenarioTests stay green. Add the ADR-0011 bullet. Run B.

## 4. Agent trailer check and docs

Dependencies: after group 2 (tools test project and ToolRunner) and group 3 (the agent guide).

Files:
- New `tools/agent-trailer-check.cs`.
- New `.github/agent-authors.txt`.
- `tools/README.md`: a trailer-check section.
- New `tests/Karu.Tools.Tests/AgentTrailerCheckTests.cs` and `AgentAuthorsTests.cs`.
- `samples/backoffice/AGENTS.md`: the agent identity section (design D10).
- `README.md`:
  - the Quickstart `migrations check` line;
  - the `tests/Karu.Tools.Tests` row in the test table;
  - a Licences line;
  - a Branch protection section naming the D4 job ids `backend`, `sample`, `web`, `licences` and `agent-trailers`.

Test:

    export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Tools.Tests --filter 'FullyQualifiedName~AgentTrailer|FullyQualifiedName~AgentAuthors|FullyQualifiedName~Licence' && dotnet run tools/agent-trailer-check.cs -- main HEAD

Then run B.

- [ ] 4.1 Implement the trailer check per design D7. Verify in AgentTrailerCheckTests, using temp `git init` repositories with commits authored through `GIT_AUTHOR_*` and signing off:
  - an agent commit with a trailer passes;
  - a human commit without a trailer passes;
  - an agent commit without a trailer fails naming SHA, email and subject;
  - an empty trailer value fails;
  - a mid-body `Requested-by:` fails;
  - an agent merge commit without a trailer fails;
  - a mixed-case email fails;
  - an unknown base fails with the resolve message;
  - a missing author list fails;
  - the counts line is printed on success.
- [ ] 4.2 Write `.github/agent-authors.txt` and the guide's agent identity section (D10). Verify in AgentAuthorsTests:
  - the list contains `hermes@agents.karu.invalid` and only email lines;
  - the guide section contains `Hermes (agent)`, the email, `--trailer "Requested-by:` and the no-global-config rule.

  Also verify that `dotnet run tools/agent-trailer-check.cs -- main HEAD` passes on this branch.
- [ ] 4.3 Update the README (D10) and `tools/README.md`. Verify that every documented command runs as written from the root: `migrations check`, the licence check and the trailer check. Check that the Branch protection section names required review, the five job ids, and blocked force pushes and deletion (group 5's test asserts this against ci.yml). Run B.

## 5. CI workflow

Dependencies: after groups 1, 2 and 4.

Files:
- New `.github/workflows/ci.yml`.
- `web/playwright.config.ts`: `retries` and `forbidOnly` only.
- New `tests/Karu.Tools.Tests/WorkflowTests.cs`.
- `docs/adr/0017-testing-model-logic.md` and `docs/adr/0020-pilot-app-exit-criteria.md`: More Information bullets.
- `docs/design/karu-design-plan.md`: one status line under Traceability and tooling.
- `docs/design/karu-phase-5-plan.md`: one status line in stage 5.3.

Test:

    export PATH=$HOME/.dotnet:$PATH && dotnet build Karu.slnx && dotnet test tests/Karu.Tools.Tests --filter FullyQualifiedName~Workflow && git diff --exit-code main -- .github/workflows/sdk-consumers.yml

Then run B and F.

- [ ] 5.1 Write `ci.yml` exactly per design D4. Re-verify the setup-node v7.1.0 SHA through `gh api repos/actions/setup-node/git/ref/tags/v7.1.0`, or curl on the same REST path when `gh` is missing, and record the command output in the commit message. Verify in WorkflowTests:
  - the triggers, the read-only permissions, no job-level permissions, and no `secrets.` or `pull_request_target`;
  - the pin regex and version comment on every `uses:`, and the checkout/setup-dotnet SHAs equal to sdk-consumers.yml;
  - a positive timeout on every job, the bash default shell, and no continue-on-error, `|| true`, `|| :` or `set +e`;
  - the postgres service with its health check and the KARU_TEST_POSTGRES value;
  - the sample job steps;
  - the web job order and working directory;
  - the licences job order;
  - the agent-trailers `if`, `fetch-depth: 0`, the head-SHA checkout, and the SHAs passed through `env`;
  - sdk-consumers.yml's SHA-256 is unchanged.
- [ ] 5.2 Add `retries: process.env['CI'] ? 1 : 0` and `forbidOnly: !!process.env['CI']` to playwright.config.ts. Verify that WorkflowTests asserts both strings, and that F passes locally (no `CI` set, so zero retries) with no new skips.
- [ ] 5.3 Add the README Branch-protection test to WorkflowTests: every ci.yml job id appears as a required check, plus required review and the force-push/deletion block. Run each CI step's command locally in job order:
  - sample: build, validate, migrations check, test;
  - licences: restore, `npm ci --ignore-scripts`, licence check;
  - agent-trailers: `dotnet run tools/agent-trailer-check.cs -- main HEAD`.

  Every command must exit 0. Record the outputs.
- [ ] 5.4 Add the ADR-0017 bullet (CI runs scenarios and Playwright; drop "CI/app-kit integration" from the follow-up sentence) and the ADR-0020 bullet (CI and trailers enforce criterion 3). Add the design-plan and phase-5 status lines. Run B and F.

## 6. Integration and acceptance evidence only

Dependencies: after group 5. This group owns no implementation, test or doc files. A defect goes back to its owning group, then acceptance is rerun.

Files: none. Record evidence in the apply session.

Test:

    export PATH=$HOME/.dotnet:$PATH && : "${KARU_TEST_POSTGRES:?Set KARU_TEST_POSTGRES}" && openspec validate add-ci-and-governance --strict && (cd web && npm ci) && dotnet build Karu.slnx && dotnet test Karu.slnx && dotnet run --no-build --project src/Karu.Cli -- validate samples/backoffice && dotnet run --no-build --project src/Karu.Cli -- migrations check samples/backoffice && dotnet run --no-build --project src/Karu.Cli -- test samples/backoffice && dotnet run tools/licence-check.cs && dotnet run tools/agent-trailer-check.cs -- main HEAD && git diff --exit-code main -- .github/workflows/sdk-consumers.yml

Then run F.

- [ ] 6.1 Run the command above and F. Inspect the totals: PostgreSQL tests must execute, and the only skips are the ones in design D11. Record the commands, totals and named skips.
- [ ] 6.2 Run the phase gate's negative checks in disposable copies only, then delete the copies:
  - a sample copy with a new Product field and no migration fails `migrations check`, naming the field;
  - a copy with a PostgreSQL script deleted fails, naming the dialect and number;
  - a licence fixture with an unlisted licence fails, naming package, version and licence;
  - a temp repository with a Hermes-authored commit without `Requested-by:` fails the trailer check.

  Confirm afterwards that the sample bytes are unchanged (`git status --porcelain samples/` is empty).
- [ ] 6.3 Review the branch against the five delta specs and `git diff main --stat`:
  - no model, schema, migration, snapshot, package or sdk-consumers.yml change;
  - every `uses:` is pinned;
  - no masked failure;
  - every exception has its reason;
  - the guide agrees with AGENTS.md and the ADRs.

  Finish with `openspec validate add-ci-and-governance --strict`. Report any remaining failure honestly.

## Workflow follow-up

- These artifacts are planning only. Implementation needs a separate apply request and a clean, committed planning tree.
- After apply, the user pushes the branch and opens the pull request. The CI run on that pull request is the stage gate, and the planner does not push. A first failure on `postgres:17` or on the hosted Playwright run goes back as a fix wave, not as a weakened workflow.
- After merge, the owner switches on the README's branch protection by hand.
- Archive, spec sync, history squash, push and PR creation happen only when separately requested.
