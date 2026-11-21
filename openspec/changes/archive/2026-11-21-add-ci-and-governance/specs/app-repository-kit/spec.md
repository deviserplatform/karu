# Spec Delta: app-repository-kit

## Purpose

Gives every Karu app repository, starting with the backoffice sample, a ready workspace for BAs, designers, developers and agents. It wires editor schema checks, a validate task, an agent guide and folder ownership, so humans and agents produce valid models through the same files (ADR-0011).

## ADDED Requirements

### Requirement: Editor schema mapping
The sample SHALL ship `.vscode/settings.json` mapping `**/app.yaml` to the manifest schema, `**/*.app.yaml`, `**/*.ui.yaml` and `**/*.scenarios.yaml` to their schemas, and each of `infra/connectors.yaml`, `datasources.yaml`, `identity.yaml`, `jobs.yaml` and `notifications.yaml` to its schema. It MUST set YAML version 1.2 and turn off SchemaStore and the Kubernetes CRD store.

#### Scenario: Every sample YAML file has one schema
- **GIVEN** the sample's `.vscode/settings.json`
- **WHEN** a test matches every `.yaml` file of the sample, outside `bin/`, `obj/` and `data/`, against the mapped globs
- **THEN** each file matches exactly one schema, every mapped schema path exists from the sample folder, and that schema is the one `karu validate` uses for the file

#### Scenario: Offline editor settings
- **GIVEN** the sample's `.vscode/settings.json`
- **WHEN** a test reads it
- **THEN** `yaml.yamlVersion` is `1.2`, and `yaml.schemaStore.enable` and `yaml.kubernetesCRDStore.enable` are false

### Requirement: Recommended extension and validate task
The sample SHALL ship `.vscode/extensions.json` recommending `redhat.vscode-yaml`. It SHALL also ship `.vscode/tasks.json` with a default build task that runs `karu validate` on the workspace folder. The task's problem matcher MUST turn each validator line `<file>:<line>:<col>: <error|warning> KARU<nnn>: <message>` into a Problems entry at that position, resolving the file against the workspace folder.

#### Scenario: Problem matcher reads real output
- **GIVEN** a copy of the sample with a feature misspelled in `app.yaml`
- **WHEN** a test runs `karu validate` on the copy and applies the task's problem-matcher regular expression to every diagnostic line
- **THEN** each line matches, and file, line, column, severity, code and message equal the diagnostic's values

#### Scenario: Recommended extension
- **GIVEN** the sample's `.vscode/extensions.json`
- **WHEN** a test reads it
- **THEN** its recommendations are exactly `redhat.vscode-yaml`

### Requirement: Agent guide for app repositories
The sample SHALL ship an `AGENTS.md` agent guide. It describes the folder layout, which role owns which folders, naming rules, and the exact `validate`, `test`, `migrations add`, `migrations check` and `migrate` commands. It states that a generated migration is never hand-edited unless the commit message says so. It explains the `Requested-by:` trailer and how Hermes sets its own git author. It MUST NOT contradict the repository's AGENTS.md or the ADRs.

#### Scenario: Guide names the commands that work
- **GIVEN** the sample's `AGENTS.md`
- **WHEN** a test extracts every `karu` command line from it
- **THEN** each names a command from the CLI usage text with its argument shape, and the `validate` and `migrations check` lines, run on the sample, exit 0

#### Scenario: Guide covers the rules
- **GIVEN** the sample's `AGENTS.md`
- **WHEN** a test reads it
- **THEN** it mentions `features/`, `themes/`, `extensions/`, `migrations/` and `infra/`, the `Requested-by:` trailer, the agent author list, and the rule about hand-edited generated migrations

### Requirement: Ownership example
The sample SHALL ship `CODEOWNERS.example` in GitHub CODEOWNERS syntax with placeholder teams: BAs own `/features/`, designers own `/themes/`, developers own `/extensions/` and `/migrations/`. A comment says to copy it to `.github/CODEOWNERS` and replace the placeholder teams.

#### Scenario: Owners per folder
- **GIVEN** the sample's `CODEOWNERS.example`
- **WHEN** a test parses its non-comment lines
- **THEN** `/features/` has the BA team, `/themes/` the designer team, `/extensions/` and `/migrations/` the developer team, and no other path is listed

### Requirement: Kit files do not change the model
The kit files MUST NOT be read by the model loader. Adding them changes no diagnostic, effective UI, snapshot or scenario result of the sample.

#### Scenario: Sample still valid
- **GIVEN** the sample with the kit files
- **WHEN** `karu validate samples/backoffice` runs
- **THEN** it exits 0 with the same output as without the kit files
