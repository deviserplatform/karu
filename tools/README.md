# tools

Small .NET 10 file-based apps for repository checks. They use the .NET SDK only (no `#:package`) and run from the repository root. Run each tool's tests with `dotnet test tests/Karu.Tools.Tests`.

## Licence check

Fails when a NuGet or npm dependency, direct or transitive, has a licence that is not on the allow list and has no named exception.

### Running it

    export PATH=$HOME/.dotnet:$PATH
    dotnet restore Karu.slnx
    (cd web && npm ci)
    dotnet run tools/licence-check.cs

Options: `--root <dir>` checks another tree (default: the current directory) and `--allow <file>` uses another allow list (default: `<root>/tools/licences.allow.txt`). `--help` prints the usage.

- Exit 0: every package passes. Prints `licence check passed: <x> NuGet and <y> npm packages`.
- Exit 1: any failure. One sorted line per failing package, `<ecosystem> <name> <version>: licence '<licence>' is not allowed`, then `licence check failed: <n> package(s)`. A project that is not restored, a package without a `.nuspec` or a missing `web/node_modules` also fail, with the command to run (`dotnet restore Karu.slnx` or `npm ci` in `web/`).
- Exit 2: usage error.

What is read: every project in `Karu.slnx` and every project those reference (`obj/project.assets.json`, each package's `.nuspec`), and every `package.json` under `web/node_modules`, scoped and nested at any depth. The reported licence is the SPDX expression of the package; a licence file shows as `file:<path>`, a licence URL alone as `url:<url>`, and no licence as `none`. These three forms and `UNLICENSED` or `SEE LICENSE IN ...` fail unless an exception names them.

### Allow-list format

`tools/licences.allow.txt` holds one entry per line. Blank lines and lines starting with `#` are ignored.

- A plain line is an allowed SPDX id, matched case-insensitively (`MIT`). A term such as `Apache-2.0 WITH LLVM-exception` is allowed only when listed whole.
- `OR` needs one allowed side, `AND` needs both, parentheses group, and `AND` binds tighter than `OR`.
- An exception line allows one package under exactly the licence it reports:

      exception: <nuget|npm> | <package> | <licence as reported> | <reason>

  Fields are trimmed. The reason is required. An empty reason, an unknown ecosystem or a malformed line fails the check and names the line number.

### Adding an exception

1. Run the check and copy the failing package name and the licence it reports from the failure line.
2. Check the real licence of the package. Only open-source licences are acceptable (see AGENTS.md).
3. Add the line with a reason that says why the licence is acceptable and where the package is used, for example:

       exception: npm | some-package | MPL-2.0 | build-time only, file-level copyleft, not bundled

4. Review the line in the pull request. Exceptions match by name and exact reported licence, not by version, so updates pass while the licence stays the same. A licence change fails again and needs a new review.

An exception that matches no installed package prints `warning: exception for <eco> <name> matched no package` and does not fail (for example the `lightningcss-linux-x64-gnu` binary on another platform).

## Agent trailer check

Fails when a commit by an AI agent has no `Requested-by:` trailer naming the person who asked for the change. Agents are the author emails listed in `.github/agent-authors.txt`; commits by anyone else need no trailer.

### Running it

    dotnet run tools/agent-trailer-check.cs -- <base> <head> [--authors <file>]

It checks every commit reachable from `<head>` and not from `<base>` (`git log <base>..<head>`), merge commits included. Run it from the repository root; `--authors` uses another list (default: `.github/agent-authors.txt` under the current directory). For example, before opening a pull request: `dotnet run tools/agent-trailer-check.cs -- main HEAD`.

- Exit 0: prints `checked <n> commit(s), <m> by agents`.
- Exit 1: one line per failing commit, `<sha> <email> "<subject>": agent commit without a Requested-by: trailer`, then `agent trailer check failed: <n> commit(s)`. An unknown revision prints `cannot resolve revision '<rev>'` and a missing author list prints `agent trailer check failed: author list '<path>' not found`; both exit 1.
- Exit 2: usage error.

Git decides what a trailer is: `Requested-by: <value>` in the last paragraph of the message, as `git commit --trailer "Requested-by: <name> <email>"` writes it. A `Requested-by:` line in the middle of the body, or with an empty value, does not count. Only the author email is compared (ignoring case); the committer is ignored.

### Author list

`.github/agent-authors.txt` holds one email per line. Blank lines and lines starting with `#` are ignored. A new agent adds its email in the same pull request as its first commit. The agent's own setup is in `samples/backoffice/AGENTS.md` (Agent identity).

## Release smoke test

Checks a release bundle, the extension SDK packages or the CLI tool package before `.github/workflows/release.yml` publishes them (ADR-0029, ADR-0040). Run it from the repository root after building the model's extension projects.

    dotnet run tools/release-smoke.cs -- bundle <bundle-dir> <model-dir> [--version <v>]
    dotnet run tools/release-smoke.cs -- packages <feed-dir> <model-dir> --version <v>
    dotnet run tools/release-smoke.cs -- tool <feed-dir> <model-dir> --version <v>

`bundle`:
1. Checks the layout: `bin/karu`, `bin/karu-runtime` (`.exe` on Windows), `web/index.html`, `schemas/manifest.schema.json`, `LICENSE` and `README.txt`.
2. Runs both executables with `--version`. With `--version <v>`, each must print a version that starts with `<v>`.
3. Runs `karu validate`, `karu migrations check` and `karu migrate --database <temporary file>` on the model.
4. Starts `karu-runtime` in Development on a free loopback port, without `--web-root` and with inherited `KARU_*` settings cleared. It then expects:
   - `GET /api/session`: 200 with `devUsers`;
   - `GET /`: 200 with the bundled `index.html`;
   - `GET /theme.css`: 200 `text/css`.

`packages`:
1. Checks that the feed folder holds `<id>.<v>.nupkg` for each of the six packages: Karu.Extensions.Sdk, .Generator and .Testing, Karu.Model, Karu.Extensions and Karu.Metamodel.
2. Copies the model to a temporary folder and adds a `Directory.Build.props` (net10.0 defaults).
3. Adds a `NuGet.Config` that takes `Karu.*` from the feed only.
4. Replaces each extension project's `ProjectReference` into `src/Karu.*` with a `PackageReference` at `<v>`.
5. Runs `dotnet build` on the extension projects and `dotnet test` on the `*.Tests` projects. NuGet caches are private to the run, and packages other than Karu's come from nuget.org.

`tool`:
1. Checks that the feed folder holds `Karu.Cli.<v>.nupkg`.
2. Installs it with `dotnet tool install --tool-path` into a temporary folder, from the feed only (a `NuGet.Config` that clears every other source) and with private NuGet caches. When `DOTNET_ROOT` is not set, the tool runs on the dotnet that installed it.
3. Runs the installed `karu` with `--version`, then `validate`, `migrations check` and `migrate --database <temporary file>` on the model, as `bundle` does.

Exit codes:
- Exit 0: prints one `ok ...` line per step, then `release smoke passed: bundle`, `release smoke passed: packages <v>` or `release smoke passed: tool <v>`.
- Exit 1: one `missing <file>` line per missing file, or the failing step with its process output, then `release smoke failed: <reason>`.
- Exit 2: usage error.

The tests in `tests/Karu.Tools.Tests` run a full bundle check only when `KARU_TEST_BUNDLE` names an unpacked bundle for the current machine.
