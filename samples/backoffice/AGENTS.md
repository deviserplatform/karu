# AGENTS.md

Guide for people and agents working in a Karu app repository. It adds to the platform rules and never replaces them.

## Layout
- `app.yaml`: the manifest (name, features, roles, theme, application-wide types).
- `features/<f>/`: `<f>.app.yaml`, `<f>.ui.yaml`, optional `<f>.scenarios.yaml` and `*.sql` query files.
- `infra/`: `connectors`, `datasources`, `identity`, `jobs` and `notifications` `.yaml` files.
- `themes/<name>/theme.css`: one folder per theme.
- `extensions/<Project>`: C# extensions and their tests.
- `migrations/<dialect>/*.sql` and `migrations/model-snapshot.json`: the generated schema scripts.
- `data/`: local databases, git-ignored. Never commit it.

## Ownership
`CODEOWNERS.example` maps folders to roles: business analysts own `features/`, designers own `themes/`, developers own `extensions/` and `migrations/`. Copy it to `.github/CODEOWNERS` and replace the placeholder teams.

## Naming
- Feature folders are lowercase (`catalogue`). Entities and pages are PascalCase. Fields are lowercase-first (`unitPrice`).
- Reference other elements by name, qualified as `Feature.Element` across features (ADR-0015).

## Rules
- YAML holds configuration only. Loops, branching and algorithms go to C# extensions under `extensions/`.
- Migrations are pure SQL under `migrations/<dialect>/`. Data access never bypasses the query compiler.
- The application model never references the UI or infrastructure models.

## Commands
Run them from the app root. In the Karu platform repository `karu` means `dotnet run --project src/Karu.Cli --` and the folder is `samples/backoffice`.

```
karu validate .
karu test .
karu migrations add . <name>
karu migrations check .
karu migrate .
karu fmt .
```

- `validate` prints every model problem as `<file>:<line>:<col>: <error|warning> KARU<nnn>: <message>`. Fix all errors first.
- `test` runs the feature scenarios in private SQLite databases.
- `migrations add` writes the next script for every declared dialect and updates the snapshot.
- `migrations check` exits 1 naming each difference between the model, its snapshot and the scripts, and writes nothing.
- `migrate` applies pending scripts to the data source. It refuses a script that still holds a `karu_review(...)` placeholder.
- `fmt` rewrites the model files in the model style and keeps every comment. It writes nothing when the model would load differently. Run it before committing; `karu fmt --check .` is the CI form.

## Generated migrations
Never hand-edit a generated migration or `migrations/model-snapshot.json`. Change the model, then run `migrations add`.
Only exception: replacing `karu_review(...)` placeholders, which review expects. A hand edit, including that one, is allowed only when the commit message says so and why.
After every model change, run `validate` and `migrations check` and commit the model and its migration together.

## Commit trailers
A commit made by an agent carries a `Requested-by: <name> <email>` trailer naming the person who asked for the work. Human commits need no trailer.

## Agent identity
An agent commits under its own identity, so Git shows who wrote the change. Hermes uses the name `Hermes (agent)` and the email `hermes@agents.karu.invalid`, set for that one commit:

```
GIT_AUTHOR_NAME="Hermes (agent)" GIT_AUTHOR_EMAIL=hermes@agents.karu.invalid \
GIT_COMMITTER_NAME="Hermes (agent)" GIT_COMMITTER_EMAIL=hermes@agents.karu.invalid \
git commit -m "<message>" --trailer "Requested-by: <name> <email>"
```

The same with options instead of environment variables:

```
git -c user.name="Hermes (agent)" -c user.email=hermes@agents.karu.invalid commit -m "<message>" --trailer "Requested-by: <name> <email>"
```

- Never run `git config --global` (or edit the user's global git config) to set the agent identity. It would change the user's own commits.
- `.github/agent-authors.txt` must list the agent's email. A new agent adds its email in the same pull request as its first commit.
- The trailer names the person who asked for the change. Human commits need no trailer.
- CI fails a pull request that holds an agent commit without a non-empty `Requested-by:` trailer.
