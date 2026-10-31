# Findings: yaml-validator spike

Phase 0 spike for ADR-0001, 0002, 0011 (primary) and 0015, 0016, 0009 (secondary). Throwaway code. Everything is
untracked, nothing is committed. The work finished well inside the 3-hour box.

## Verdicts

| # | Question | Verdict |
|---|---|---|
| 1 | YAML parsing with file, line and column for every node (keys, flow-mapping scalars, list items) | **VALIDATED** |
| 2 | .NET JSON Schema validation of the parsed YAML, with error locations mapped back to YAML line:col | **VALIDATED**, with a library caveat (keywords silently ignored, see below) |
| 3 | D2 condition grammar as JSON Schema: autocomplete, readable errors, no DSL | **VALIDATED** for the schema and the CLI. Readable CLI errors need a grammar-aware oneOf post-processor. Editor messages are part of Q4. |
| 4 | Same schemas through the Red Hat YAML extension give inline errors and completion | **PARTIAL**: settings are written and the schemas use only keywords the extension supports. Not seen in VS Code. Needs VSCODE-CHECK.md section 1. |
| 5 | Cross-file checks in the validator (references, layer rules, duplicates, contract kinds) | **VALIDATED** |
| 6 | Validator output in the Problems panel through a task + problem matcher | **PARTIAL**: the task and matcher are written, and a test checks the matcher regex against real output. Not seen in VS Code. Needs VSCODE-CHECK.md section 2. |
| 7 | `schemaVersion` in app.yaml easy to require and check | **VALIDATED** |
| 8 | Error readability for a BA (five verbatim messages) | **PARTIAL**: schema and rule messages are clear after custom formatting. Raw YAML syntax messages are parser jargon, and deep condition breadcrumbs are long. No BA has read them yet. |

## What was built

```text
spikes/yaml-validator/
  sample-app/                      clean model, laid out as ADR-0001
    app.yaml                       manifest: schemaVersion, name, features, roles, navigation root
    features/orders/orders.app.yaml, orders.ui.yaml
    features/catalogue/catalogue.app.yaml
  schemas/                         draft-07 JSON Schemas shared by the CLI and VS Code
    manifest.schema.json, app.schema.json, ui.schema.json, condition.schema.json ($ref'd by app and ui)
  src/Karu.Validator/              console: dotnet run -- validate <folder>
    YamlTree.cs      YAML -> positioned tree (YamlDotNet parser events) -> JToken + token->node map
    SchemaCheck.cs   NJsonSchema validation, oneOf branch selection, BA-oriented messages
    ModelRules.cs    symbol table per feature, reference resolution, layer rules, other cross-file rules
    ModelValidator.cs  manifest/version first, feature discovery, then schema + rules
  tests/make_fixtures.py           generates 30 broken copies of sample-app (one mistake each) + expected.txt
  tests/Karu.Validator.Tests/      63 xunit tests, fixtures/
  .vscode/settings.json, tasks.json, extensions.json
  VSCODE-CHECK.md                  manual checklist for Q4 and Q6
```

About 2,100 lines in C#, schemas and tests together. Error codes: KARU1xx YAML, KARU2xx schema, KARU3xx references and
values, KARU4xx layer rules, KARU5xx duplicates, KARU6xx manifest/layout/version.

## What worked

**Q1: positions.** YamlDotNet's low-level `Parser` gives a start mark on every `Scalar`, `MappingStart` and
`SequenceStart` event. A ~150-line builder turns these into a tree where keys are positioned nodes too. A test pins
exact positions for a key, a key and a value inside a flow mapping (`{ type: string, max: 20 }` → `max` at 4:31, `20`
at 4:36), an item in a flow sequence and an item in a block sequence. The builder also does what a model loader
needs anyway: it reports duplicate keys (KARU501) instead of throwing, and rejects anchors, aliases and `<<` merge
keys with a location (KARU105). Plain scalars resolve with the YAML 1.2 core schema, as the Red Hat extension does by
default, so `yes` and `on` are text, not booleans.

**Q2: schema errors at the right place.** NJsonSchema validates a `JToken` built from the tree. Each
`ValidationError` carries the failing `Token`, and a reference-identity dictionary maps every token (and every
`JProperty`, for key positions) back to its YAML node. All 30 fixtures assert the exact `file:line:col`, for example
`maxLength` at 5:63 inside a flow mapping. NJsonSchema's own `Path` is Json.NET syntax, not an RFC 6901 pointer:
`#/entities.Order`, `#/stateMachines['Order.status']`. Mapping by token identity avoids parsing it. For pointer-based
libraries (Corvus, or a future switch) `YamlFile.PointerToNode("/stateMachines/Order.status/Draft/0")` is
implemented and tested, including keys that contain dots.

**Q3: the condition grammar fits JSON Schema.** `condition.schema.json` is a `oneOf` of 7 branches: `all`, `any`,
`not`, compare (`op` in eq/ne/lt/le/gt/ge/contains/startsWith, scalar or `{param}` value), `in` (list or `{param}`),
`isNull` (no value), and the shorthand `{ field: value | [values] }`. The branches are mutually exclusive. `op` acts
as a discriminator, and the shorthand's key pattern excludes the reserved words with a lookahead,
`^(?!(all|any|not|field|op|value)$)[a-z]...`. `null` is never a valid value. 9 valid shapes pass, including the
design-plan shorthand and nesting. 11 invalid shapes each give exactly one error: unknown operator, `EQ` (operators
are case-sensitive), `in` with a scalar, `eq` with a list, `isNull` with a value, `value: null`, `{status: null}`,
missing `op`, empty `all`, a capitalised field, and an invented `and:` keyword. It stays a fixed grammar: no expressions,
no functions, no arithmetic.

**Q5: cross-file rules.** Each rule has its own fixture with an exact location, and each test asserts that no other
error codes appear (no cascades):
- unresolved local reference (KARU301, with "Did you mean 'OrderLine'?")
- unresolved `Feature.Element` (KARU301)
- unknown feature (KARU302)
- unqualified cross-feature reference (KARU301 with "write 'Catalogue.Customer'")
- wrong element kind (KARU303)
- contract kind mismatch or no kind (KARU304)
- unknown field and path (KARU305), through refs, e.g. `customer.vip`
- enum value or transition not allowed (KARU306)
- undeclared role (KARU307)
- unknown template (KARU308)
- app model references a UI page (KARU401)
- entity references a command (KARU402)
- duplicate YAML key (KARU501)
- the same name for two element kinds in one feature (KARU502)
- duplicate feature in the manifest (KARU503)
- listed feature folder missing (KARU601)
- unlisted folder and stray file in a feature folder (warnings KARU602 and KARU604, unit test)

If a file has a syntax error, references into its feature are not reported, which stops a broken UI file from
producing "no page named X" noise.

**Q7: schemaVersion.** One schema line, `schemaVersion: { type: integer, enum: [1] }`, plus `required`. The
validator checks it before anything else and stops on a missing or unknown version (KARU603), because schemas for
version 1 cannot judge a version-2 model. There are 2 fixtures. A quoted `"1"` is also rejected, with "schemaVersion
must be the number 1, not the text "1"; remove the quotes". That was checked by hand and has no test.

**Done criteria.** `dotnet run -- validate <folder>` prints `file:line:col: severity CODE: message` and exits 1 on
errors, 0 on a clean model, 2 on usage errors. There is at least one fixture per Q5 rule and per schema error class
(wrong type KARU203, unknown key KARU201, missing required KARU202, bad operator KARU204), plus bad name KARU205,
YAML syntax KARU101 (2) and version KARU603 (2).

### Five real error messages, verbatim (from fixture runs, cwd = fixture folder)

```text
features/orders/orders.app.yaml:5:63: error KARU201: unknown key 'maxLength' in field 'number' of entity 'Order'. Allowed keys: type, ref, required, unique, max, min, values, computed
features/orders/orders.app.yaml:28:35: error KARU204: 'gte' is not allowed as 'op' in query 'OrderReview' > 'where' > 'all' > item 2 > 'any' > item 1. Did you mean 'gt'? Use one of: eq, ne, lt, le, gt, ge, in, contains, startsWith, isNull
features/orders/orders.app.yaml:6:24: error KARU301: field 'customer' of entity 'Order' refers to 'Customer', but there is no entity named 'Customer' in feature 'Orders'. 'Customer' exists in feature 'Catalogue': write 'Catalogue.Customer'.
features/orders/orders.app.yaml:19:11: error KARU401: query 'OpenOrders' refers to page 'OrderList'. The application model must not reference the UI model; reference an entity instead
features/orders/orders.app.yaml:14:24: error KARU402: field 'product' of entity 'OrderLine' refers to command 'SubmitOrder'. Entities must not reference commands or pages; a field can only reference another entity
```

Weaker ones, also verbatim:

```text
features/orders/orders.app.yaml:15:40: error KARU203: 'required' in field 'quantity' of entity 'OrderLine' must be true or false, but is 'yes'
features/orders/orders.app.yaml:29:46: error KARU203: 'value' in query 'OrderReview' > 'where' > 'all' > item 2 > 'any' > item 2 must be text, a number or true/false (not empty; use op: isNull for 'no value'), but is empty
features/orders/orders.ui.yaml:6:5: error KARU101: YAML syntax error: While parsing a block mapping, did not find expected key.
features/orders/orders.ui.yaml:8:35: error KARU101: YAML syntax error: the file could not be read after this point. Check for an unclosed '[' or '{' or a missing quote (parser: Operation is not valid due to the current state of the object.)
```

## What didn't work, or only with effort

- **oneOf errors are unreadable without help.** NJsonSchema returns a `NotOneOf` error with the errors of all 7
  branches. Picking "the branch with the fewest errors" gave wrong advice twice in this spike:
  `op: in, value: Draft` came out as "'in' is not allowed as 'op'", and a typo inside `all:` came out as "'all' is
  not a valid name". The fix that works scores errors by depth: only errors on the condition object or its direct keys
  count as "wrong form", and an `op` enum miss costs the most. That is grammar knowledge in the CLI. For operators, the
  allowed list is hard-coded to the full 10, because the chosen branch may only know `[in]`.
- **NJsonSchema 11.6.1 silently ignores keywords that VS Code enforces.** A probe showed 0 errors for `const`,
  `if/then/else`, `propertyNames`, `dependencies` and `dependentRequired`. Lookahead regexes, `patternProperties`
  and `minProperties` do work. So the CLI and the editor would disagree on any schema that uses the ignored keywords.
  The spike avoids them, and `SchemaKeywordTests` fails the build if one is added. I checked that the test fails when
  `const` is inserted. This is what limits the grammar design: no `if op == in then value is array`. That is why
  `in` and `isNull` are separate branches.
- **YAML syntax messages come from YamlDotNet, in parser jargon** ("While parsing a block mapping, did not find
  expected key."). They need a translation table in Phase 1. The location quality also varies:
  - The tab-indentation error is reported at 1:1. The spike scans for the first tab-indented line instead.
  - Some errors carry the enclosing construct as `Start` and the real position as `End`. The spike uses `End` when it
    is on a later line.
  - An unclosed `[` followed by more lines throws `InvalidOperationException`, not `YamlException`, from
    `Scanner.ScanPlainScalar` (YamlDotNet 18.1.0). It is caught and reported at the last parsed node. At end of
    file, the same mistake gives a proper `YamlException`.
- **Cross-file errors appear only after running the task.** The schema cannot know element names, so typing
  `query: OpenOrderz` shows nothing until the validator runs (VSCODE-CHECK 1.18 / 2.5). Schema mistakes show twice
  in Problems when both the extension and the task report them (VSCODE-CHECK 2.6).
- **Not seen:** VS Code itself. The extension's wording, especially for the oneOf condition errors, is unknown.

## Surprises

- **JsonSchema.Net is no longer an option.** Since 9.0.0 (current 9.5.0) the package licence is the "Open Source
  Maintenance Fee" EULA (`OSMFEULA.txt` in the nuspec; json-everything announced a monthly fee for organisations).
  The brief rules that out. Older MIT versions (8.x) still exist but are frozen.
- **NJsonSchema gives the token rather than a pointer.** That made mapping easier than expected. Its `Path` would
  have been the hard part, because of the `['Order.status']` quoting.
- **Names need a case convention for references to be unambiguous.** `Catalogue.Customer` (Feature.Element),
  `customer.name` (field path) and `Order.status` (Entity.field, the state machine key) all contain a dot. They can
  only be told apart because element and feature names are PascalCase and fields are camelCase. The schemas enforce
  this (KARU205), and it should be written into ADR-0015.
- **References are typed by position, not by name.** The same name used for an entity and an event in one feature
  makes every reference ambiguous. So the validator requires uniqueness across all element kinds in a feature
  (KARU502), not just within a section.
- **"Contract declared with no kind" can be checked by the schema** (`required: [kind]`). The validator's job is
  checking the kind against its use: `rules:` needs `kind: rule`, `computed:` needs `kind: calculation` (KARU304).
  `HasAtLeastOneLine:` with an empty value reports one type error (KARU203) plus KARU304. The schema's redundant
  "missing kind" error is suppressed for non-objects.
- **SchemaStore auto-association** is on by default in the Red Hat extension. Today the catalogue has no entry that
  matches `app.yaml` or `*.app.yaml` (checked the live catalogue). The workspace still turns it off, so the result
  does not depend on a third-party catalogue.

## ADR impact

**ADR-0001 (one file per layer per feature): KEEP, amend.** The layout validated cleanly, and the layer split let
the validator apply the app→UI rule per file. Proposed addition to Decision Outcome:
*"The manifest `app.yaml` lists the features (`features: [orders, catalogue]`). Each feature is a lowercase folder
`features/<name>/` holding at most `<name>.app.yaml` and `<name>.ui.yaml`; other YAML files there are reported. The
feature's qualifier in references is its folder name in PascalCase (`orders` → `Orders`). The validator rejects any
reference from an application file to a UI element."*

**ADR-0002 (structured conditions): KEEP, amend.** The grammar fits a schema without becoming a DSL. Add to Decision
Outcome, after the data-access spike's operator sentence:
*"In YAML a condition takes one of four forms: `{ field, op, value }`; `{ all: [...] }` or `{ any: [...] }`;
`{ not: condition }`; or the shorthand `{ <field>: value | [values] }`, where several keys must all hold. `in` takes a
list, `isNull` takes no value, and any value may be `{ param: name }`. The words all, any, not, field, op and value
cannot be field names in the shorthand."*
Add to Consequences: *"Bad, because readable errors for the oneOf of condition forms need platform post-processing
(`op` is the discriminator); the schema alone does not give good messages."*

**ADR-0009 (domain inside the application model): KEEP, amend wording.** Enforcement worked (KARU402). Make the rule
precise: *"An entity's fields, children and computed values may reference only entities and contracts. Never
commands, queries, events or pages."* The spike enforces commands and pages, as the ADR says. It also blocks queries
and events, because an entity reference resolves only to entities.

**ADR-0011 (VS Code with JSON Schemas and Git): KEEP, amend; final verdict pending VSCODE-CHECK.md.** Proposed
addition:
*"The app repository ships `.vscode/settings.json` (mapping `**/app.yaml`, `**/*.app.yaml` and `**/*.ui.yaml` to the
platform schemas, YAML 1.2, SchemaStore off), `extensions.json` recommending `redhat.vscode-yaml`, and a `validate`
task whose problem matcher puts validator errors in the Problems panel. The same schema files drive the editor and
the CLI. They use only keywords both validators enforce: draft-07 without `const`, `if/then/else`, `propertyNames` or
`dependencies`, guarded by a test."*
Add to Consequences: *"Bad, because reference and layer errors appear only after running the validate task, not while
typing, until a Karu language server exists."*

**ADR-0015 (references by name, `Feature.Element`): KEEP, amend.** Resolution, did-you-mean hints and a "write
`Catalogue.Customer`" hint for cross-feature names all worked. Add:
*"Element and feature names are PascalCase; field names are camelCase. So `Catalogue.Customer` is a cross-feature
reference, `customer.name` is a field path and `Order.status` is an entity field. An unqualified name resolves only
inside its own feature. Names are unique within a feature across all element kinds (entity, query, event, command,
contract, page)."*

**ADR-0016 (schema version field): KEEP, amend.** It cost one schema line and about 20 lines of validator. Add:
*"`schemaVersion` is a required integer in `app.yaml` only (feature files inherit it). The validator reads it first
and stops with one error on a missing or unsupported version, rather than reporting the new format's keys as
unknown."* Consider moving "Needed by" from Phase 2 to Phase 1, since the field is already validated here.

## How to reproduce

Versions: .NET SDK 10.0.403 (`~/.dotnet`), target `net10.0`, WSL Ubuntu 24.04.

| Package | Version | Licence (from nuspec) | Why |
|---|---|---|---|
| YamlDotNet | 18.1.0 | MIT | YAML parser events with marks |
| NJsonSchema | 11.6.1 | MIT | JSON Schema validation |
| ↳ Newtonsoft.Json | 13.0.3 | MIT | transitive |
| ↳ Namotion.Reflection | 3.5.0 | MIT | transitive |
| ↳ NJsonSchema.Annotations | 11.6.1 | MIT | transitive |
| xunit | 2.9.3 | Apache-2.0 | tests |
| xunit.runner.visualstudio | 3.1.5 | Apache-2.0 | tests |
| Microsoft.NET.Test.Sdk | 18.11.0 | MIT | tests |

No FluentAssertions. The `dotnet new xunit` template's `coverlet.collector` was removed, because the brief does not
allow it.

**Why NJsonSchema.** Candidates checked on nuget.org on 2026-10-28:
- JsonSchema.Net 9.5.0 is excluded: OSMF maintenance-fee EULA.
- Corvus.Json.Validator 5.7.9 is Apache-2.0 with no paid tier, and has the most complete draft 2019-09/2020-12
  support. But it generates and compiles C# with Roslyn at runtime (it depends on `Microsoft.CodeAnalysis.CSharp`
  5.3.0 and about 12 code-gen packages), which is heavy for a CLI and the runtime loader.
- NJsonSchema 11.6.1 is MIT with no paid tier or fee. It is mature and small. It returns the failing `JToken`, which
  made exact YAML positions trivial, and its `ValidationErrorKind` enum maps cleanly to BA messages.

Cost of the choice: older keyword coverage (see "What didn't work"). If Phase 1 needs `if/then` or `const`, re-test
Corvus before changing the schemas.

Commands (from `spikes/yaml-validator`):

```bash
export PATH=$HOME/.dotnet:$PATH
python3 tests/make_fixtures.py          # regenerate the 30 broken fixtures (already generated)
dotnet test                              # 63 tests
cd src/Karu.Validator
dotnet run -- validate ../../sample-app
dotnet run -- validate ../../tests/Karu.Validator.Tests/fixtures/schema-bad-operator
```

Final run, real output:

```text
$ dotnet test
Passed!  - Failed:     0, Passed:    63, Skipped:     0, Total:    63, Duration: 1 s - Karu.Validator.Tests.dll (net10.0)

$ dotnet run -- validate ../../sample-app
model is valid
exit=0

$ dotnet run -- validate ../../tests/Karu.Validator.Tests/fixtures/schema-bad-operator
../../tests/Karu.Validator.Tests/fixtures/schema-bad-operator/features/orders/orders.app.yaml:28:35: error KARU204: 'gte' is not allowed as 'op' in query 'OrderReview' > 'where' > 'all' > item 2 > 'any' > item 1. Did you mean 'gt'? Use one of: eq, ne, lt, le, gt, ge, in, contains, startsWith, isNull
1 error(s), 0 warning(s)
exit=1
```

Test breakdown: 4 location/parsing, 1 clean model, 30 broken fixtures (exact location, no extra error codes),
1 coverage-of-rules, 1 layout warnings, 2 VS Code config consistency, 2 CLI exit codes, 20 condition-schema cases,
2 schema-keyword guard / schema loading.

VS Code: follow VSCODE-CHECK.md and send back its results table. Q4 and Q6 move to VALIDATED or INVALIDATED from that.
