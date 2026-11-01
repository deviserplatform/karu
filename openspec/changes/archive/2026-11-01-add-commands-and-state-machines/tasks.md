# Tasks: add-commands-and-state-machines

## Dependency overview

```text
wave 1:  1 App model loading       2 Identity and hint loading   3 Query and write building   4 Renderer: session, read-only, progress
wave 2:  5 Command rules (after 1)          6 Access, identity and hint rules (after 1, 2)
         7 Record service (after 1, 3)      8 Command engine and _actions (after 1, 3)
         9 Effective UI per user (after 1, 2)   10 Runtime identity and session (after 1, 2)
         11 Renderer: action buttons and dialogs (after 4)
wave 3:  12 Runtime enforcement and endpoints (after 7, 8, 9, 10)   13 CLI `karu ui --user` (after 2, 9)
wave 4:  14 Sample and integration (after 1-13)
```

The groups in one wave own disjoint files and test files, so they can run in parallel worktrees. Where two groups of
one wave edit the same source file (groups 1 and 2 in `MetamodelBuilder.cs`), each group's task names the methods it
may touch. Only one group per wave runs the Playwright gate (groups 4 and 11). The parent runs the frontend gate
after each merge.

Shared rules for every group:
- Before starting, read proposal.md, design.md and the delta specs of this change. Do not edit anything under
  `openspec/`.
- Treat spikes as reference only. Port and adapt their code; never reference a spike path from production code.
- Add no NuGet or npm package.
- Commit as `add-commands-and-state-machines: group <n>`.
- Backend gate, run before reporting done:
  `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES="Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu" && dotnet test Karu.slnx`.
  Start the `karu-postgres` podman container first (src/Karu.Runtime/README.md). Every group must leave the full suite
  green, not only its own project.
- Frontend gate, for groups 4, 11 and 14 only: `cd web && npm ci && npm run build && npx playwright test`.
- `samples/backoffice` stays unchanged until group 14. Earlier groups test against code-built models or their own
  fixture folders.
- Give `dotnet test` and git merges a timeout of 600 s. They are slow on /mnt/d.

## 1. Application model loading: schemas, metamodel types, access lookup, builder

Files:
- `schemas/app.schema.json`, `schemas/manifest.schema.json`.
- `src/Karu.Metamodel/{AppModel,FeatureDef,EntityDef,FieldDef}.cs`.
- New in `src/Karu.Metamodel/`: `CommandDef.cs`, `StateMachineDef.cs`, `Access.cs`, `ActionConditions.cs`.
- `src/Karu.Model/MetamodelBuilder.cs`: only `BuildModel`, `BuildEntity`, `BuildField` and new private methods
  placed after them.
- `src/Karu.Model/Diagnostics/Codes.cs`: every code of design D3.
- New stubs `src/Karu.Model/Rules/CommandRules.cs` and `AccessRules.cs`, each with an empty
  `Check(LoadedModel, List<Diagnostic>)`, wired in `src/Karu.Model/Rules/ModelRules.cs`.
- New tests: `tests/Karu.Model.Tests/CommandLoadingTests.cs`, `tests/Karu.Model.Tests/fixtures/cmd-*/`,
  `tests/Karu.Metamodel.Tests/AccessTests.cs`, `tests/Karu.Metamodel.Tests/ActionConditionsTests.cs`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Metamodel.Tests`,
then the backend gate.

- [x] 1.1 Extend the two schemas with exactly the keywords of design D2. Move the field schema to
      `definitions.field`. Use `type` lists, not oneOf, for `transition.from` and `permissions` entries.
      Verify with `CommandLoadingTests`:
      - the `cmd-lifecycle` fixture (Product lifecycle, commands, permissions, roles) loads with no diagnostics;
      - schema errors at the right line and column for command `handler`, `rules` and `emits`, top-level `events`, a
        `sets` value `today`, `kind: archive`, and a permissions entry with key `write`;
      - `SchemaKeywordTests` still passes.
- [x] 1.2 Add the metamodel types and members of design D1: `AppModel.Roles`/`AccessChecks`/`Commands`/`FindCommand`,
      `FieldDef.Default`, the `EntityDef` init properties, `StateMachineDef`, `CommandDef` with `CommandKind`,
      `TransitionDef`, `SetDef` and `SetToken`, and `FeatureDef.Commands`. Keep every existing constructor
      signature. Verify that `dotnet build Karu.slnx` compiles with no edits outside this group's files.
- [x] 1.3 Add `Access` and `Caller` per design D1/D4, and `ActionConditions` per design D8. Verify with
      `AccessTests` (code-built models):
      - deny by default for missing entries and lists;
      - `Caller.Unrestricted`;
      - access checks off without roles;
      - a `kind: delete` command uses the entity's `delete` list.
      Verify with `ActionConditionsTests`:
      - update is `Not(readonlyWhen)` ANDed with the explicit update `availableWhen`;
      - a command is `status In from` ANDed with `availableWhen`;
      - null when no condition applies.
- [x] 1.4 In `MetamodelBuilder.BuildModel`, build roles, field defaults, read-only state fields, state machines,
      `readonlyWhen` (through `QueryRules.ReadCondition`), commands (qualified entity, transition field resolved
      when there is one machine, input fields through `BuildField`, `sets` tokens) and permissions.
      Verify in `CommandLoadingTests`:
      - the metamodel scenarios "Product lifecycle built", "Command with several sources" and "Brand permissions";
      - "Pilot roles" (six roles in order).
- [x] 1.5 Add all D3 constants to `Codes.cs`, with their doc comments and the 8xx range in the class summary. Add the
      empty `CommandRules` and `AccessRules` and call them from `ModelRules.Apply` after `ReferenceRules`.
      Run the backend gate. Existing fixtures and the sample have none of the new keys and must stay green.

## 2. Identity file and action hints: schemas, loader, builder

Files:
- `schemas/identity.schema.json` (new), `schemas/ui.schema.json` (top-level `actions`).
- `src/Karu.Model/Schema/SchemaCheck.cs` (`Identity`), `src/Karu.Model/Karu.Model.csproj` (embed the new schema),
  `src/Karu.Model/ModelLoader.cs` (read the optional `infra/identity.yaml`; `LoadedModel.Identity`).
- `src/Karu.Model/MetamodelBuilder.cs`: make the class `partial`, add `BuildResult.Identity`, set it in
  `Build(LoadedModel)`, and read `actions` in `BuildFeatureUi`. Do not touch `BuildModel`, `BuildEntity` or
  `BuildField`.
- `src/Karu.Model/MetamodelBuilder.Identity.cs` (new), `src/Karu.Metamodel/Infra/IdentityDef.cs` (new),
  `src/Karu.Metamodel/Ui/UiOverrides.cs` (`FeatureUi.Actions`, `ActionHintDef`).
- Tests: `tests/Karu.Model.Tests/IdentityLoadingTests.cs` (new), `tests/Karu.Model.Tests/fixtures/identity-*/` (new),
  `tests/Karu.Model.Tests/SchemaKeywordTests.cs`, `tests/Karu.Metamodel.Tests/LayerBoundaryTests.cs`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests && dotnet test tests/Karu.Metamodel.Tests`,
then the backend gate.

- [x] 2.1 Write `identity.schema.json` and the `actions` block of `ui.schema.json` per design D2. Embed the identity
      schema, add `SchemaCheck.Identity`, and update `SchemaKeywordTests` to 5 files including `identity`.
      Verify:
      - `SchemaKeywordTests` passes;
      - `IdentityLoadingTests` gets schema errors at the right position for `provider`, a user without `roles`,
        `password`, hint `placement`, and `intent: loud`.
- [x] 2.2 In `ModelLoader`, read `infra/identity.yaml` when present and validate it with the identity schema. A missing
      file is not an error here; group 6 adds KARU706.
      Verify that the model-loading scenario "Identity file validated" and a model without the file both load as
      specified.
- [x] 2.3 Add the `Infra` identity types and build `BuildResult.Identity` (null without the file), and
      `FeatureUi.Actions` from valid hints. Extend `LayerBoundaryTests` so that it fails when a non-`.Ui`,
      non-`.Infra` metamodel type uses an `.Infra` type, and show that it catches a planted violation.
      Verify with the metamodel scenarios "Pilot dev users" (on an `identity-pilot` fixture) and "Application model
      does not reference the identity".
- [x] 2.4 Run the backend gate.

## 3. Query and write building: matching, reverse references, guarded update, soft delete

Files:
- `src/Karu.Data/Query/QueryResolver.cs` (`Matching`, `ReferencedBy`), `src/Karu.Data/Dialect/Contracts.cs`
  (`IWriteBuilder.Update` guard, `SoftDelete`), `src/Karu.Data.Sqlite/SqliteWriteBuilder.cs`,
  `src/Karu.Data.PostgreSql/PostgreSqlWriteBuilder.cs`, `src/Karu.Data/Records/FieldRules.cs` (`ValidateFields`).
- New tests: `tests/Karu.Data.Tests/MatchingTests.cs`, `tests/Karu.Data.Tests/Records/ValidateFieldsTests.cs`,
  `tests/Karu.Data.Sqlite.Tests/CommandWriteGoldenSqlTests.cs`,
  `tests/Karu.Data.Sqlite.Tests/golden/{transition_product,soft_delete_product,matching_product}.sqlite.sql`,
  `tests/Karu.Data.Sqlite.Tests/MatchingQueryTests.cs`, and the same three PostgreSQL test files and golden files
  under `tests/Karu.Data.PostgreSql.Tests/`.
- Do not edit `RecordService.cs` (group 7) or the existing golden test files.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES=... && dotnet test tests/Karu.Data.Tests && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Data.PostgreSql.Tests`,
then the backend gate.

- [x] 3.1 Add `QueryResolver.Matching` and `ReferencedBy` per design D9, built on the existing `Scope`, `Live` and
      condition resolution, with joins for reference paths. Verify with `MatchingTests`:
      - the resolved query selects only root `id`;
      - live first, then `id IN`, then the condition;
      - a self reference excludes its own id.
- [x] 3.2 Add the optional guard to `IWriteBuilder.Update` and add `SoftDelete`, in both providers. Pin
      `transition_product`, `soft_delete_product` and `matching_product` in golden files for both dialects. Verify
      that `update_product.*.sql` is unchanged and that no value appears in the SQL text.
- [x] 3.3 Write `MatchingQueryTests` for both dialects with the same code-built fixture, data and expectations:
      - `startsWith: ok` matches `OK-1` but not `Øk` or null;
      - `Not(status in [Discontinued])` on a null status matches nothing (ADR-0002);
      - a reference path condition;
      - `ReferencedBy` counts live rows only;
      - a guarded update whose guard misses affects 0 rows;
      - `SoftDelete` stores a UTC time that reads back equal, to the millisecond, on both.
      Run with `KARU_TEST_POSTGRES` set and confirm that none were skipped.
- [x] 3.4 Split `FieldRules.Validate` into the field-list core `ValidateFields(fields, body, ownerLabel)`, with no
      change in behaviour. Verify with `ValidateFieldsTests` (input fields: required, `maxLength`, `unknownField`
      naming the owner) and the unchanged `FieldRulesTests`. Then run the backend gate.

## 4. Renderer: session, sign-in, read-only fields, state progress

Files:
- `web/src/app/core/metadata.ts` (every new key of design D10, so that group 11 only consumes them).
- `web/src/app/core/session.ts` (new), `web/src/app/app.config.ts`, `web/src/app/app.ts` (header user, switch,
  sign-out).
- `web/src/app/templates/sign-in.ts` (new), `web/src/app/templates/state-progress.ts` (new),
  `web/src/app/templates/form-fields.ts` (disabled `readOnly` controls; `updatePayload` skips them),
  `web/src/app/templates/detail-template.ts` (read-only mode, progress).
- `web/e2e/fixtures.ts` (session mocks, `readOnly`, `stateField`, `_actions`), `web/e2e/session.spec.ts` (new),
  `web/e2e/readonly.spec.ts` (new).
- Do not edit `web/e2e/smoke.spec.ts` or `list-template.ts` (group 11).

Test: `cd web && npm ci && npm run build && npx playwright test`.

- [x] 4.1 Add the D10 types to `metadata.ts`: `readOnly`, `recordActions` with `input`, `stateField`, and the record
      `_actions`. Add `SessionService` per design D11, called before the metadata in the app initializer, with a
      404 counting as access off.
      Verify that `npm run build` passes and that the existing specs, including `smoke.spec.ts` against today's
      runtime, still pass unchanged.
- [x] 4.2 Add the sign-in page and the header user control. In `session.spec.ts` (mocked), cover the web-renderer
      scenarios:
      - "Sign in as a dev user": the POST body and the header name;
      - "Switch user": a reload, after which the warehouse metadata has no `Brands`;
      - "Runtime without sessions";
      - sign-out sends `DELETE /api/session`.
- [x] 4.3 Make `readOnly` fields disabled and leave them out of `updatePayload`. Add a read-only detail mode when
      `_actions` exists without `update`, and the `stateField` progress with `aria-current="step"`. In
      `readonly.spec.ts`, cover the scenarios "Read-only state field not sent", "Record that cannot be edited",
      "Records without actions" and "Active product" (progress), in both viewport projects.
- [x] 4.4 Run the frontend gate.

## 5. Command and state-machine rules (after group 1)

Files:
- `src/Karu.Model/Rules/CommandRules.cs`.
- `src/Karu.Model/Rules/NameRules.cs`: command name casing, and KARU505 across entities, queries, pages and commands.
- `src/Karu.Model/Rules/FieldRules.cs`: KARU312 `default`, plus input fields through the existing field checks.
- New tests: `tests/Karu.Model.Tests/CommandRuleTests.cs`, `tests/Karu.Model.Tests/fixtures/cmd-rules-*/` (or temp
  folders built in the tests).
- Do not edit `Codes.cs` (group 1 added the codes) or `UiRules.cs` (group 6).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests`, then the backend gate.

- [x] 5.1 State machine rules: KARU801, KARU802, KARU803 and KARU312. Write one `CommandRuleTests` case per commands
      and model-loading scenario: "Unknown state", "State field without default", "Not an enum field", "Enum
      default", "Default not a value" and "Default on another type".
- [x] 5.2 Command rules:
      - `on` uses KARU310/311 with did-you-mean;
      - KARU804, KARU805 and KARU806, the last at the move's next state in the state machine;
      - KARU807;
      - KARU808 and KARU809, with the type compatibility of design D3;
      - conditions through `QueryRules.ReadCondition`, with KARU323 for `{ param }`;
      - names through `NameRules`.
      Write one test per scenario: "Unknown entity", "Command that does nothing", "Command named like an entity",
      "Move not allowed", "Move without a command", "Transition without a state machine", "Several sources",
      "Valid sets", "Unknown token", "Undeclared input", "Setting the state field", "Type mismatch", "Delete only
      for drafts", "Transition on a kind command", "Two delete commands", "Misspelt path" and "Value of the wrong
      type". Add `$user` without roles (KARU809).
- [x] 5.3 Skip the command checks of a feature whose application file has schema errors, so that one broken key does
      not cascade. Verify with a test that a misspelt command key reports only its schema error. Then run the
      backend gate.

## 6. Roles, permissions, identity and action-hint rules (after groups 1 and 2)

Files: `src/Karu.Model/Rules/AccessRules.cs`, `src/Karu.Model/Rules/UiRules.cs` (KARU406), new tests
`tests/Karu.Model.Tests/AccessRuleTests.cs` and `tests/Karu.Model.Tests/UiActionRuleTests.cs`. Do not edit `Codes.cs`
or `CommandRules.cs`.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Model.Tests`, then the backend gate.

- [x] 6.1 Permission rules: KARU810 for an unknown element, a `kind` command, or the wrong shape for an entity or a
      command; KARU811 for undeclared roles; and the KARU812 warning. Write one test per access-control scenario:
      "Undeclared role", "Entry for a standard command", "List for an entity" and "Command nobody may run".
- [x] 6.2 Identity rules: KARU706 (roles declared, no identity file), KARU811 for dev user roles, KARU506 for a
      duplicate dev user. Write tests for "Roles without identity", an undeclared dev role, and a duplicate name.
- [x] 6.3 Hint rules in `UiRules`: KARU406 with did-you-mean, skipped when the feature's application file has errors.
      Write tests for "Misspelt command" and "Hint on an explicit delete". Then run the backend gate.

## 7. Record service: state fields, readonlyWhen, delete (after groups 1 and 3)

Files:
- `src/Karu.Data/Records/RecordService.cs`, `src/Karu.Data/Records/FieldRules.cs` (the state-field `readOnly`
  message), `src/Karu.Data/Records/UpdateResult.cs` (NotAvailable), `src/Karu.Data/Records/DeleteResult.cs` (new).
- New tests: `tests/Karu.Data.Sqlite.Tests/Records/StateFieldTests.cs`,
  `tests/Karu.Data.Sqlite.Tests/Records/DeleteTests.cs`, and the same two files under
  `tests/Karu.Data.PostgreSql.Tests/Records/`.
- Do not edit `src/Karu.Data/Commands/` (group 8).

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES=... && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Data.PostgreSql.Tests`,
then the backend gate.

- [x] 7.1 State fields per design D6: create fills defaults, a state field in the body gets `readOnly` with the
      "changes only through commands" message, and update keeps the stored state. Write tests per dialect on a
      code-built lifecycle model for "New product starts as Draft", "Status in a create body" and "Update keeps the
      state".
- [x] 7.2 Refuse an update with `readonlyWhen` or an explicit update `availableWhen` (UpdateResult NotAvailable,
      nothing written), using `ActionConditions.Update` and `QueryResolver.Matching` in the update transaction.
      Write a test per dialect for "Discontinued product".
- [x] 7.3 Add `RecordService.Delete` per design D6: live check, explicit delete `availableWhen`, `ReferencedBy` over
      every referencing field with one error per referencing entity, then `SoftDelete`. Write tests per dialect:
      - "Delete a product";
      - "Delete twice";
      - "Delete refused by condition";
      - "Brand in use" (message names Products and 2);
      - "References from deleted records do not count";
      - "Category used as a parent";
      - soft-delete "Row kept after delete" and "Deleted SKU free again".
      Run with `KARU_TEST_POSTGRES` set and confirm that none were skipped. Then run the backend gate.

## 8. Command engine and per-record actions (after groups 1 and 3)

Files:
- New in `src/Karu.Data/Commands/`: `CommandService.cs`, `CommandResult.cs`, `RecordActions.cs`.
- New tests: `tests/Karu.Data.Sqlite.Tests/Commands/CommandServiceTests.cs`,
  `tests/Karu.Data.Sqlite.Tests/Commands/RecordActionsTests.cs`, and the same two files under
  `tests/Karu.Data.PostgreSql.Tests/Commands/`.
- Do not edit `RecordService.cs`. Use its public `Get` to read back.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES=... && dotnet test tests/Karu.Data.Sqlite.Tests && dotnet test tests/Karu.Data.PostgreSql.Tests`,
then the backend gate.

- [x] 8.1 Add `CommandService.Run` per design D7, with steps in this order: live, input, availability, values,
      guarded write, read-back. Write tests per dialect on a code-built model with the lifecycle and a cancel-style
      command with `input` and `sets`:
      - "Publish a product";
      - "Sets from input";
      - `$now` reads back equal to the millisecond;
      - `$user` holds the caller name;
      - "Unknown command or record" (missing record → NotFound);
      - "Wrong state" (the message names Active);
      - "Missing input";
      - an unknown input key;
      - "Condition false";
      - a guard that misses because of a concurrent state change → NotAvailable, with nothing written.
- [x] 8.2 Add `RecordActions.For` per design D8. Write tests per dialect:
      - "Draft product for a manager" → `update`, `PublishProduct`;
      - "Read-only product for an admin" → `delete`;
      - "Read-only caller" → empty;
      - access checks off → every action whose state allows it;
      - the order is update, delete, then commands in declaration order.
- [x] 8.3 Add the parity test "Condition on a nullable text field" to both `RecordActionsTests` files, with the same
      data and expectations. Run with `KARU_TEST_POSTGRES` set and confirm that none were skipped. Then run the
      backend gate.

## 9. Effective UI per user (after groups 1 and 2)

Files: `src/Karu.Ui/EffectiveUi.cs`, `src/Karu.Ui/UiMetadata.cs` (the new optional members of design D10), new tests
`tests/Karu.Ui.Tests/AccessUiTests.cs` and `tests/Karu.Ui.Tests/RecordActionUiTests.cs`, and
`tests/Karu.Ui.Tests/golden/product-metadata.json`. Fix only the existing metadata assertions in
`tests/Karu.Runtime.Tests/SampleUiTests.cs` and `tests/Karu.Cli.Tests/UiCommandTests.cs` if the gate shows any. Do
not add files to `tests/Karu.Runtime.Tests` (group 10 does).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Ui.Tests`, then the backend gate.

- [x] 9.1 Add `EffectiveUi.Compute(AppModel, UiOverrides, Caller)` and `ComputeFeature(..., Caller)`. The existing
      overloads mean `Caller.Unrestricted`. The method:
      - filters pages and navigation by read;
      - shows the create page and action only with create permission;
      - drops empty groups;
      - takes the start route from the first remaining item.
      Write tests from code-built models plus overrides: "Warehouse metadata" and "Same metadata for the same roles".
- [x] 9.2 Add `recordActions` (standard labels `karu.actions.*`, command labels `<feature>.commands.<Command>`, hints,
      hints of `kind` commands on their standard action, `input` fields), `readOnly` on detail state fields,
      `stateField`, and create pages without state fields and without empty sections. Write tests for "Manager
      actions on products", "Input fields", "Labels of standard actions", "Product status", "Entity without a state
      machine", the ui-metadata "Product form fields" and "Product detail sections" (on a code-built lifecycle model),
      and "Default single section".
- [x] 9.3 Regenerate `product-metadata.json` and review it: only additions (`recordActions`, update and delete for the
      unrestricted caller). Run the backend gate.

## 10. Runtime identity and session (after groups 1 and 2)

Files:
- `src/Karu.Runtime/RuntimeHost.cs`: the authentication scheme, session endpoints, gate, Development check and the
  no-roles warning. Do not change `ApiEndpoints.Map` calls beyond passing what it already takes.
- New in `src/Karu.Runtime/`: `DevIdentity.cs`, `SessionEndpoints.cs`, `AccessGate.cs`.
- `src/Karu.Runtime/README.md`: running in Development, signing in with curl.
- New tests: `tests/Karu.Runtime.Tests/SessionApiTests.cs`, `tests/Karu.Runtime.Tests/DevIdentityStartupTests.cs`,
  and `tests/Karu.Runtime.Tests/fixtures/catalogue-access/` (a copy of `catalogue-ui` plus roles, the pilot catalogue
  permissions and `infra/identity.yaml`).
- Do not edit `ApiEndpoints.cs` (group 12) or existing test files.

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Runtime.Tests`, then the backend gate.

- [x] 10.1 Add the `KaruDev` authentication handler and `Caller` resolution per design D5. Add `GET`, `POST` and
      `DELETE /api/session`. Write tests on `catalogue-access`, run with `--environment Development`:
      - "Sign in" (cookie flags HttpOnly and SameSite=Strict);
      - "Unknown dev user";
      - sign-out clears the user;
      - "Access checks off" on the `catalogue-ui` fixture.
- [x] 10.2 Add the 401 gate for `/api/*` except `/api/session`. Write tests:
      - "No session" for data, list and metadata;
      - session endpoints stay open;
      - a model without roles needs no session and logs the "access checks are off" warning (the `No roles` scenario).
- [x] 10.3 Refuse `devIdentity` outside Development with exit 2. Write a test for "Refused in production" (Production
      and the default environment), and check that the message names `--environment Development`. Document the
      Development run and the curl sign-in in `src/Karu.Runtime/README.md`, and check the documented commands against
      a running runtime on the fixture. Then run the backend gate.

## 11. Renderer: action buttons, confirm and input dialogs (after group 4)

Files:
- New: `web/src/app/templates/record-actions.ts`, `web/src/app/templates/action-dialogs.ts`.
- `web/src/app/templates/list-template.ts` (row and card buttons, reload, errors), `web/src/app/templates/detail-template.ts`
  (header buttons, command result, delete → list).
- `web/e2e/fixtures.ts` (mocks: `recordActions`, command and delete endpoints, 403 and 409), `web/e2e/actions.spec.ts`
  (new).
- Do not edit `web/e2e/smoke.spec.ts`.

Test: `cd web && npm ci && npm run build && npx playwright test`.

- [x] 11.1 Add the buttons component per design D11: filter by `_actions` and `recordActions`, `hidden`, intent
      styles, and no `update` button on rows. Put it on rows, cards and the detail header. In `actions.spec.ts`
      (mocked, both viewports), cover "Row button by state", "Hidden hint", and "Run a command from the detail page"
      (POST URL, then the returned status and the new buttons).
- [x] 11.2 Add the confirm modal and the input dialog, built with `form-fields.ts`. Cover "Confirm a discontinue"
      (nothing sent), "Input dialog" (required message, then the body), "Delete from the list" (`DELETE`, then
      reload), and a delete from the detail page that returns to the list.
- [x] 11.3 Show 403 and 409 messages above the list or at the top of the detail page, and reload afterwards. Cover
      "Referenced brand". Check that the phone layout with row buttons has no horizontal scroll. Then run the
      frontend gate.

## 12. Runtime enforcement and endpoints (after groups 7, 8, 9 and 10)

Files:
- `src/Karu.Runtime/ApiEndpoints.cs`.
- `src/Karu.Runtime/RuntimeHost.cs`: register `CommandService`, and the metadata cache per role set (design D10).
- `src/Karu.Runtime/README.md` (endpoint list).
- New tests: `tests/Karu.Runtime.Tests/AccessApiTests.cs`, `CommandApiTests.cs`, `DeleteApiTests.cs`,
  `RecordActionsApiTests.cs`, `PostgresCommandApiTests.cs`, and `tests/Karu.Runtime.Tests/fixtures/catalogue-commands/`
  (`catalogue-access` plus:
  - the lifecycle;
  - `readonlyWhen: { status: Discontinued }`;
  - Product fields `note`, `discontinuedAt` and `discontinuedBy`;
  - `DiscontinueProduct` with `input: { reason }` and `sets` using all three tokens;
  - an `ArchiveProduct` command with `availableWhen`;
  - `kind: delete` on Product with `availableWhen`;
  - Brand and Category `delete: [Admin]`;
  - the hints).
- Existing assertions on exact item keys in `ApiTests.cs`, `ListPageApiTests.cs`, `RecordByIdApiTests.cs`,
  `ReferenceApiTests.cs`, `PostgresApiTests.cs`, `PostgresListPageApiTests.cs` and `SampleUiTests.cs`.

Test: `export PATH=$HOME/.dotnet:$PATH && export KARU_TEST_POSTGRES=... && dotnet test tests/Karu.Runtime.Tests`,
then the backend gate.

- [x] 12.1 Check permissions on every endpoint per the access-control spec (D4: before the lookup), with 403
      `forbidden` messages per D10. Write `AccessApiTests` on `catalogue-commands` for "Warehouse may not edit",
      "Command role", "Lookup needs read on the target", "Missing delete list", and query and list-page reads.
- [x] 12.2 Add `POST /api/command/{feature}/{Command}/{id}` (empty body as `{}`; 404, 409 and 422 per spec) and
      `DELETE /api/data/{feature}/{Entity}/{id}` (204, 404, 409 `notAvailable` and `referenced`). Write
      `CommandApiTests` and `DeleteApiTests`, one per commands and data-api scenario on the fixture. Include "Refused
      command" (error shape) and the `X-Karu-Model-Commit` header.
- [x] 12.3 Add `_actions` as the last key per design D8 to data lists, list-page rows, GET by id, POST, PUT and command
      responses. Leave it off query and lookup. Make update return 409 `notAvailable` for `readonlyWhen`
      ("Discontinued product"). Switch the metadata to `EffectiveUi.Compute(model, ui, caller)`, cached per role
      set. Write `RecordActionsApiTests` for "Draft product for a manager", "Read-only product for an admin",
      "Read-only caller", "Warehouse metadata" over HTTP, and equal bytes for two users with the same roles. Update
      the existing exact-key assertions in the files listed above.
- [x] 12.4 Write `PostgresCommandApiTests` (lifecycle, a refusal, delete referenced, and the parity case "Condition on
      a nullable text field" over HTTP), run with `KARU_TEST_POSTGRES` set. Document the new endpoints in the README
      and check its curl examples against the fixture. Run the backend gate and confirm that no PostgreSQL test was
      skipped.

## 13. CLI `karu ui --user` (after groups 2 and 9)

Files: `src/Karu.Cli/Program.cs`, `tests/Karu.Cli.Tests/UiCommandTests.cs`,
`tests/Karu.Cli.Tests/fixtures/ui/catalogue-access/` (new: roles, permissions and identity).

Test: `export PATH=$HOME/.dotnet:$PATH && dotnet test tests/Karu.Cli.Tests`, then the backend gate.

- [x] 13.1 Parse `ui <folder> [feature] [--user <name>]` per design D12, and update the usage text. Write tests:
      - `--user warehouse.dev` prints no `BrandList` and no `create` action on `ProductList`;
      - "Unknown user" exits 2, naming the user and listing the dev users;
      - `--user` on a model without identity exits 2;
      - without `--user`, the output equals `EffectiveUi.Compute(..., Caller.Unrestricted)`;
      - the existing `ui` tests stay green.
- [x] 13.2 Run the backend gate. The end-to-end comparison with a running runtime is task 14.2.

## 14. Sample and integration (after groups 1 to 13)

Files:
- `samples/backoffice/app.yaml`, `samples/backoffice/features/catalogue/catalogue.app.yaml`, `catalogue.ui.yaml`,
  `samples/backoffice/infra/identity.yaml` (new), as in design D13.
- `tests/Karu.Model.Tests/PilotModelTests.cs`.
- `tests/Karu.Runtime.Tests/TestSupport.cs`: `--environment Development` for sample copies, and a sign-in helper.
- Sample-based runtime and PostgreSQL tests that post or put `status` or call without a session.
- `tests/Karu.Cli.Tests/CliTests.cs`, `tests/Karu.Cli.Tests/UiCommandTests.cs` ("Same as the runtime").
- `web/e2e/serve.sh` (`--environment Development`), `web/e2e/smoke.spec.ts`.
- Docs: `docs/design/pilot-model/README.md` ("Built in" column; question 5 answered: the three tokens),
  `docs/design/pilot-model/features/catalogue/catalogue.app.yaml` (Brand and Category `delete: [Admin]`, Product
  `readonlyWhen`), `docs/adr/0023-standard-commands-and-conditions.md` (the `sets` tokens open point marked settled,
  with an amended date), the build-status row in `docs/design/karu-design-plan.md`.

Test: the backend gate with `KARU_TEST_POSTGRES` set, then the frontend gate.

- [x] 14.1 Apply the D13 sample changes. Verify:
      - `dotnet run --project src/Karu.Cli -- validate samples/backoffice` prints `model is valid`;
      - `dotnet run --project src/Karu.Cli -- migrations add samples/backoffice` prints `no schema changes`;
      - `PilotModelTests` asserts no diagnostics plus the metamodel scenarios "Product lifecycle built" and "Pilot
        dev users", and the model-loading scenario "Pilot model loads".
- [x] 14.2 Make the sample-based tests sign in and run in Development. Remove `status` from create and update bodies:
      run `grep -rn '"status"' tests web/e2e` and review every hit. Update the ui-metadata sample assertions ("Product
      form fields" and "Product detail sections" now on the sample). Add the CLI test "Same as the runtime": `karu ui
      samples/backoffice --user warehouse.dev` against a running runtime's `/api/metadata` for that session, ignoring
      `modelCommit`.
- [x] 14.3 Extend `smoke.spec.ts` against the real runtime in both viewports:
      - sign in as `manager.dev`;
      - the start page and navigation;
      - create a product (no Status control) and see it in the list as Draft;
      - "Edit a product end to end";
      - "Product lifecycle end to end" (publish, then discontinue with confirm, then read-only);
      - switch to `warehouse.dev` (no Brands in the navigation, no create button);
      - as `admin.dev`, delete a referenced brand and see the `referenced` message.
- [x] 14.4 Update the docs listed above, and review `git diff docs/` against the specs for accuracy: the "Built in"
      column for commands, state machines, access, standard commands and `actions` hints, with `rules`, `handler`,
      `emits`, events and `placement` not yet.
- [x] 14.5 Run the backend gate with `KARU_TEST_POSTGRES` set, and fail the group if any PostgreSQL test was reported
      skipped. Then run the frontend gate. Report the test counts of both.
