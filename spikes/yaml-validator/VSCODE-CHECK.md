# VS Code check (questions 4 and 6)

The subagent that built this spike cannot see VS Code. Questions 4 and 6 stay **PARTIAL** until you run this
checklist and record the results in the table at the end. It takes about 15 minutes.

## 0. Setup (once)

1. Pick one way to open the folder:
   - **A (recommended): WSL window.** In a WSL terminal: `cd /mnt/d/Projects/Karu/karu/spikes/yaml-validator && code .`
     (needs the Microsoft "WSL" extension on Windows). The task then runs the SDK in `~/.dotnet`; `.vscode/tasks.json`
     adds `~/.dotnet` to PATH on Linux.
   - **B: plain Windows window.** File > Open Folder > `D:\Projects\Karu\karu\spikes\yaml-validator`. Schema checks
     (step 1) work the same. The task (step 2) needs a Windows .NET 10 SDK on PATH; if `dotnet --version` fails in a
     Windows terminal, use A for step 2.
2. The workspace folder must be `spikes/yaml-validator` itself, not the repository root. `.vscode/` lives in this folder.
3. When VS Code offers the recommended extension **YAML (redhat.vscode-yaml)**, install it. In a WSL window, install it
   "in WSL". Write down the extension version (Extensions view).
4. In a WSL window, build once in the terminal so the first task run is fast:
   `dotnet build` (or `~/.dotnet/dotnet build`).
5. View > Output > pick "YAML Support" in the dropdown. Note any line that mentions `schema` and an error
   (for example "Unable to load schema"). Expected: none.

Undo every edit (Ctrl+Z, or `git checkout` is NOT available: the files are untracked, so undo in the editor) before
moving on to the next step.

## 1. Question 4: inline errors and completion while typing (schema)

| # | Do this | Expected |
|---|---|---|
| 1.1 | Open `sample-app/features/orders/orders.app.yaml`. | No squiggles. The Problems panel (Ctrl+Shift+M) shows nothing for this file. |
| 1.2 | Hover over `entities` (line 1). | Tooltip "Entities by name (PascalCase)." and a schema source mentioning `app.schema.json`. This proves the `**/*.app.yaml` mapping. |
| 1.3 | Open `sample-app/app.yaml`, hover over `schemaVersion`. | Tooltip "Model format version (ADR-0016). This platform reads version 1." (manifest schema, not the app schema). |
| 1.4 | Open `sample-app/features/orders/orders.ui.yaml`, hover over `pages`. | Tooltip "Pages by name." (UI schema). |
| 1.5 | **Unknown key.** In `orders.app.yaml` line 5 change `max: 20` to `maxLength: 20`. | Squiggle on `maxLength`. Message similar to "Property maxLength is not allowed." Write down the exact text. |
| 1.6 | **Wrong type.** Line 15: change `required: true` to `required: yes`. | Squiggle on `yes`; message similar to `Incorrect type. Expected "boolean".` (YAML 1.2: `yes` is text). |
| 1.7 | **Missing required.** Line 54: change `{ kind: rule, input: Order }` to `{ input: Order }`. | Squiggle on the mapping; message similar to `Missing property "kind".` |
| 1.8 | **Bad operator.** Line 28: change `op: ge` to `op: gte`. | An error on that condition. Write down the exact text and where the squiggle is (on `gte`, on the `{`, or on the whole `where`). This is the oneOf case: the CLI says "'gte' is not allowed as 'op' ... Did you mean 'gt'?"; the extension words it differently. |
| 1.9 | **Case-sensitive operator.** Line 26: change `op: in` to `op: IN`. | An error (operators are case-sensitive). Write down the text. |
| 1.10 | **Null is not a value.** Line 29: change `value: true` to `value: null`. | An error on `null`. |
| 1.11 | **Name rule.** Line 15: change `quantity:` to `Quantity:`. | An error on `Quantity` (field names start lowercase). Write down the text; it will quote a regex. |
| 1.12 | **Version.** In `app.yaml` change `schemaVersion: 1` to `schemaVersion: 2`. | Error similar to "Value is not accepted. Valid values: 1." Then delete the whole line: error similar to `Missing property "schemaVersion".` |
| 1.13 | **Completion, field keys.** In `orders.app.yaml`, add a new line under `OrderLine` > `fields`: `      price: {  }`, put the cursor between the braces, press Ctrl+Space. | List contains `type`, `ref`, `required`, `unique`, `max`, `min`, `values`, `computed`. |
| 1.14 | **Completion, enum values.** Type `type: ` inside those braces and press Ctrl+Space. | `string`, `int`, `decimal`, `bool`, `date`, `datetime`, `enum`. |
| 1.15 | **Completion, operators.** Under `OrderReview` > `where` > `all`, add a line `        - { field: status, op:  }`, cursor after `op: `, Ctrl+Space. | The operators appear: eq, ne, lt, le, gt, ge, contains, startsWith, in, isNull (order may differ). Note whether all 10 appear. |
| 1.16 | **Completion, condition keys.** Add `        - {  }` in the same list, Ctrl+Space between the braces. | Offers `all`, `any`, `not`, `field`, `op`, `value` (from the oneOf branches). |
| 1.17 | **UI completion.** In `orders.ui.yaml`, under `OrderList` > `grid`, add a new line `      ` and press Ctrl+Space. | Offers `query`, `columns`, `userFilters`, `actions` (minus those already present). |
| 1.18 | **Cross-file errors are NOT shown while typing.** In `orders.ui.yaml` line 7 change `query: OpenOrders` to `query: OpenOrderz`. | No squiggle (expected: the schema cannot know query names). Step 2.5 catches it. |
| 1.19 | **Fixtures are validated too.** Open `tests/Karu.Validator.Tests/fixtures/schema-unknown-key/features/orders/orders.app.yaml`. | Squiggle on `maxLength` (line 5). |

## 2. Question 6: validator errors in the Problems panel (task + problem matcher)

Run the task with Terminal > Run Task... > **Karu: validate model** (or Ctrl+Shift+B, it is the default build task),
then pick the folder from the list.

| # | Do this | Expected |
|---|---|---|
| 2.1 | Pick `sample-app`. | Terminal ends with `model is valid`. Problems panel has no entries from source `karu`. |
| 2.2 | Pick `tests/Karu.Validator.Tests/fixtures/layer-app-references-ui`. | Terminal line `tests/Karu.Validator.Tests/fixtures/layer-app-references-ui/features/orders/orders.app.yaml:19:11: error KARU401: query 'OpenOrders' refers to page 'OrderList'. ...`. Problems panel: one error under that `orders.app.yaml`, source `karu`, code `KARU401`. Clicking it opens the file at line 19, column 11 (on `OrderList`). |
| 2.3 | Pick `.../fixtures/ui-unknown-column`. | Problems: KARU305 in `orders.ui.yaml` at 8:43 (on `totl`), "Did you mean 'total'?". The KARU401 entry from 2.2 is gone (each run replaces the previous ones). |
| 2.4 | Pick `.../fixtures/ref-unknown-feature` and then `.../fixtures/manifest-missing-feature`. | KARU302 at `orders.app.yaml` 14:24; then KARU601 at `app.yaml` 4:31. Each click lands on the reported position. |
| 2.5 | Keep the edit from 1.18 (`query: OpenOrderz` in `sample-app`) and run the task on `sample-app`. | Problems: KARU301 at `sample-app/features/orders/orders.ui.yaml` 7:14, "Did you mean 'OpenOrders'?". Undo the edit and run again: the entry disappears. |
| 2.6 | With the edit from 1.5 (`maxLength`) in `sample-app`, run the task on `sample-app`. | The same mistake shows twice in Problems: once from the YAML extension, once from `karu` (KARU201). Note whether this is confusing. |

## 3. Results (fill in and send back)

| Step | Pass / Fail | Exact message text or what you saw |
|---|---|---|
| Open mode (A WSL / B Windows), VS Code version, YAML extension version | | |
| 0.5 YAML Support output | | |
| 1.1 to 1.4 | | |
| 1.5 | | |
| 1.6 | | |
| 1.7 | | |
| 1.8 | | |
| 1.9 | | |
| 1.10 | | |
| 1.11 | | |
| 1.12 | | |
| 1.13 to 1.17 | | |
| 1.18, 1.19 | | |
| 2.1 | | |
| 2.2 | | |
| 2.3, 2.4 | | |
| 2.5 | | |
| 2.6 | | |

Question 4 becomes VALIDATED if 1.1 to 1.17 and 1.19 pass. Question 6 becomes VALIDATED if 2.1 to 2.5 pass.
If a step fails, the most likely causes are: the folder opened is not `spikes/yaml-validator` (schema paths are
relative to it), the extension runs on the other side of WSL, or `dotnet` is not on the task's PATH.
