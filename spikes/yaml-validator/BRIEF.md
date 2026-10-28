# Spike: yaml-validator

## Goal

Prove that one feature's YAML files can be validated against JSON Schemas plus
platform rules, with every error reported as file:line:column, and that a BA sees those
errors in VS Code both while typing (schema) and after running the validator (references and
layer rules).

## ADRs tested

- ADR-0001 One file per layer per feature (primary)
- ADR-0002 Structured conditions expressible in schema-checked YAML (primary)
- ADR-0011 VS Code with JSON Schemas and Git as the BA tool (primary)
- ADR-0015 References by name, `Feature.Element` across features (secondary)
- ADR-0016 Schema version field in app.yaml (secondary)
- ADR-0009 Validator stops entities from referencing commands or pages (secondary)

## Questions to answer

1. Can YamlDotNet (or an alternative) parse YAML while keeping file, line and column for every
   node, including keys, scalars inside flow mappings and list items?
2. Can a .NET JSON Schema validator check the parsed YAML and can its error locations (JSON
   pointers) be mapped back to YAML line and column?
3. Can the D2 condition grammar (field/operator/value; recursive all/any/not) be written as
   a JSON Schema that gives useful autocomplete and readable errors, without becoming a DSL?
4. Do the same schemas, registered through the Red Hat YAML extension in a workspace
   `.vscode/settings.json`, give inline errors and completion in VS Code for
   `*.app.yaml` and `*.ui.yaml`?
5. Can cross-file checks the schema cannot express run in the validator: unresolved
   references (local and `Feature.Element`), layer rules (app file never references UI;
   entities never reference commands or pages), duplicate names, contract names declared but
   with no kind?
6. Can validator output be shown in the VS Code Problems panel via a task with a problem
   matcher, so cross-file errors land at the right file:line?
7. Is a `schemaVersion` field in app.yaml easy to require and check?
8. How readable are the errors for a BA? Collect five real error messages verbatim.

## Scope

In: a mini app folder inside the spike shaped as ADR-0001 (app.yaml; features/orders with
orders.app.yaml and orders.ui.yaml; features/catalogue/catalogue.app.yaml), the illustrative
syntax from the design plan as the starting point; JSON Schemas for app, ui and manifest
files; a small `validate` console command; a set of deliberately broken copies for tests;
.vscode/settings.json, tasks.json and an extensions.json recommending redhat.vscode-yaml.

Out: building a metamodel, runtime, SQL, the final schema syntax (Phase 1).

## Setup and allowed dependencies

This brief allows, inside this spike only: YamlDotNet, one JSON Schema library for .NET
(candidates: JsonSchema.Net, NJsonSchema, Corvus.JsonSchema; check current licences and pick
one with no paid tier or maintenance fee; record why), xunit + test SDK. No FluentAssertions
v8+. The VS Code YAML extension is the user's to install; do not install anything on Windows.

The subagent cannot see VS Code. It must produce a short manual checklist
(VSCODE-CHECK.md) the user runs to confirm questions 4 and 6; those two stay PARTIAL until the
user confirms.

## Done means

- `dotnet run -- validate <folder>` prints `file:line:col: severity CODE: message` lines and
  exits non-zero on errors; clean model exits 0.
- `dotnet test` green, with at least one broken fixture per rule in question 5 and per
  schema error class (wrong type, unknown key, missing required, bad operator).
- VSCODE-CHECK.md with exact steps and expected results.
- FINDINGS.md written (format below), including the five verbatim errors.

## Time box

3 hours of wall-clock work. At the box, stop building and write FINDINGS.md with what exists.

## Rules

- Work only inside spikes/yaml-validator/. Add a local .gitignore for bin/ and obj/.
- Never edit openspec/, docs/ or anything outside this folder. Do not commit.
- Throwaway code: hard-code freely.

## FINDINGS.md format

Verdict (VALIDATED / PARTIAL / INVALIDATED) per question; What worked; What didn't;
Surprises; ADR impact (for each ADR above: keep, amend or supersede, with the reason and
proposed wording); How to reproduce (exact commands, versions of SDK and packages).
