# model-traceability Specification

## Purpose
Makes every running behaviour traceable to the Git commit of the model it runs, by resolving the commit at
startup and stamping it in logs, API responses and the UI.

## Requirements

### Requirement: Resolve the model commit at startup
At startup the runtime SHALL resolve the model commit: the value of `KARU_MODEL_COMMIT` when set; otherwise
the full SHA of `HEAD` of the Git repository containing the model folder, suffixed `-dirty` when files under
the model folder differ from `HEAD`; otherwise `unknown`.

#### Scenario: Clean repository
- **GIVEN** the pilot model with no uncommitted changes under `samples/backoffice`
- **WHEN** the runtime starts
- **THEN** the model commit equals the output of `git rev-parse HEAD`

#### Scenario: Uncommitted model change
- **GIVEN** an uncommitted edit to `catalogue.app.yaml`
- **WHEN** the runtime starts
- **THEN** the model commit is the HEAD SHA followed by `-dirty`

#### Scenario: Explicit commit
- **GIVEN** `KARU_MODEL_COMMIT=abc123` in the environment
- **WHEN** the runtime starts
- **THEN** the model commit is `abc123` and Git is not consulted

#### Scenario: Not a Git repository
- **GIVEN** a model folder outside any Git repository and no `KARU_MODEL_COMMIT`
- **WHEN** the runtime starts
- **THEN** the model commit is `unknown` and the runtime still starts

### Requirement: Commit in logs
The runtime SHALL log the model commit once at startup together with the model folder and dialect, and MUST
include it as a property of every request log entry.

#### Scenario: Startup log
- **WHEN** the runtime starts
- **THEN** its log contains one line with the model name, the model commit and the dialect `sqlite`

### Requirement: Commit on every API response
Every response under `/api/`, including errors, MUST carry the header `X-Karu-Model-Commit` with the model
commit. The metadata response MUST also carry it as `modelCommit`.

#### Scenario: Header on a data response
- **WHEN** a client lists products
- **THEN** the response has header `X-Karu-Model-Commit` equal to the resolved model commit

#### Scenario: Header on an error
- **WHEN** a client posts an invalid product and receives 422
- **THEN** the response still has header `X-Karu-Model-Commit`

### Requirement: Commit shown in the UI
The renderer SHALL show the first 12 characters of the model commit, plus the `-dirty` suffix when present, in the app shell's bottom status-bar footer, with the full value available as a tooltip. The existing footer-commit test identifier MUST remain on the stamp.

#### Scenario: Footer stamp
- **GIVEN** a model commit `3f9c2a1b7d4e5f60718293a4b5c6d7e8f9012345`
- **WHEN** a user opens any page
- **THEN** the status-bar footer shows `model 3f9c2a1b7d4e`

#### Scenario: Dirty stamp preserved
- **GIVEN** model commit `3f9c2a1b7d4e5f60718293a4b5c6d7e8f9012345-dirty`
- **WHEN** any page is shown in either mode or viewport
- **THEN** footer-commit shows `model 3f9c2a1b7d4e-dirty` and its tooltip holds the full value
