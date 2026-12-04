# Install Karu

Karu is released as one self-contained bundle per platform. A bundle needs no .NET runtime and no Node.js. Download it, unpack it, and put its `bin/` folder on your `PATH`. The same bundle serves for building applications on your own machine and for hosting them on a server.

Developers who have the .NET 10 SDK can instead install only the `karu` CLI from nuget.org, as a .NET tool ([Install the CLI from nuget.org](#install-the-cli-from-nugetorg)). A server always needs the bundle: only the bundle has the runtime and the web app.

## What a release contains

Every release on the [GitHub Releases page](https://github.com/karthicksundararajan/karu/releases) has these files:

| File | What it is |
|---|---|
| `karu-<version>-linux-x64.tar.gz`, `karu-<version>-linux-arm64.tar.gz` | Linux bundles |
| `karu-<version>-osx-arm64.tar.gz`, `karu-<version>-osx-x64.tar.gz` | macOS bundles (Apple silicon, Intel) |
| `karu-<version>-win-x64.zip`, `karu-<version>-win-arm64.zip` | Windows bundles |
| `Karu.Extensions.*.nupkg`, `Karu.Model.*.nupkg`, `Karu.Metamodel.*.nupkg` | NuGet packages for writing C# extensions ([Extensions](build/extensions.md)) |
| `Karu.Cli.<version>.nupkg` | The `karu` CLI as a .NET tool ([Install the CLI from nuget.org](#install-the-cli-from-nugetorg)) |
| `SHA256SUMS.txt` | Checksums of every file above |

The NuGet packages are also on [nuget.org](https://www.nuget.org/packages?q=Karu): the extension SDK from v0.1.2, and the CLI tool from v0.1.3.

A bundle unpacks to one folder:

```text
karu-<version>-<rid>/
  bin/karu            the CLI: validate, test, ui, migrations, migrate
  bin/karu-runtime    the runtime: serves the API and the web app
  web/                the web app (the runtime serves it unless told otherwise)
  schemas/            JSON Schemas of the model files, for your editor
  LICENSE  README.txt
```

On Windows the executables are `karu.exe` and `karu-runtime.exe`.

## Linux and macOS

Pick the archive for your platform. This example uses version `0.1.0` on Linux x64:

```bash
mkdir -p ~/karu && cd ~/karu
curl -LO https://github.com/karthicksundararajan/karu/releases/download/v0.1.0/karu-0.1.0-linux-x64.tar.gz
curl -LO https://github.com/karthicksundararajan/karu/releases/download/v0.1.0/SHA256SUMS.txt
sha256sum --check --ignore-missing SHA256SUMS.txt     # macOS: shasum -a 256 --check --ignore-missing SHA256SUMS.txt
tar -xzf karu-0.1.0-linux-x64.tar.gz
export PATH="$HOME/karu/karu-0.1.0-linux-x64/bin:$PATH"   # add this line to ~/.bashrc or ~/.zshrc
karu --version
```

**macOS:** the binaries are not signed or notarized. Gatekeeper blocks a downloaded unsigned program, so remove the quarantine flag from the unpacked folder once:

```bash
xattr -dr com.apple.quarantine ~/karu/karu-0.1.0-osx-arm64
```

## Windows

In PowerShell:

```powershell
New-Item -ItemType Directory -Force $HOME\karu | Out-Null; Set-Location $HOME\karu
Invoke-WebRequest https://github.com/karthicksundararajan/karu/releases/download/v0.1.0/karu-0.1.0-win-x64.zip -OutFile karu-0.1.0-win-x64.zip
(Get-FileHash karu-0.1.0-win-x64.zip -Algorithm SHA256).Hash   # compare with the line in SHA256SUMS.txt
Unblock-File karu-0.1.0-win-x64.zip
Expand-Archive karu-0.1.0-win-x64.zip -DestinationPath .
$env:Path = "$HOME\karu\karu-0.1.0-win-x64\bin;$env:Path"   # for this session; use System Properties > Environment Variables to keep it
karu --version
```

The binaries are not signed. `Unblock-File` stops SmartScreen from warning about each one. Without it, choose **More info**, then **Run anyway**, the first time.

## Install the CLI from nuget.org

If you have the .NET 10 SDK, for example because you write C# extensions, you can install the `karu` CLI as a .NET tool. This works the same on Linux, macOS and Windows, and needs no download from the release page. The tool is the same CLI as the bundle's `bin/karu`, but it holds nothing else: no `karu-runtime`, no `web/` and no `schemas/`. To run your application, or to host it, use a bundle.

For every project on your machine:

```bash
dotnet tool install --global Karu.Cli --version 0.1.3
karu --version
```

Global tools go to `~/.dotnet/tools` (`%USERPROFILE%\.dotnet\tools` on Windows). If `karu` is not found, add that folder to your `PATH` and open a new terminal.

Or pinned in your application repository. Every developer and every CI run then uses the same version, which should be the one your server's bundle runs:

```bash
dotnet new tool-manifest                       # once: writes dotnet-tools.json; commit it
dotnet tool install Karu.Cli --version 0.1.3
dotnet karu validate .
```

After a clone, and in CI, `dotnet tool restore` installs the pinned version. Run it as `dotnet karu` anywhere inside the repository. A repository tool is not on your `PATH`, so plain `karu` still means a global tool or a bundle.

Use your release's version instead of `0.1.3`. A prerelease needs `--prerelease` or its exact `--version`.

## What else you need

| Tool | Needed for |
|---|---|
| Git | Versioning your application. The runtime stamps every response with the model's commit, and without Git it reports the commit as unknown. |
| .NET 10 SDK | For building C# extensions ([Extensions](build/extensions.md)), and for the CLI from nuget.org. Models without extensions, run from a bundle, need no SDK. |
| A database server | Only for PostgreSQL ([Databases](host/databases.md)). SQLite is built in. |

## Editor support

Karu model files are YAML with JSON Schemas, so any editor with YAML schema support gives completion, hover help and validation as you type. In VS Code:

1. Install the **YAML** extension by Red Hat (`redhat.vscode-yaml`).
2. Copy the bundle's `schemas/` folder into your application repository, for example as `.karu/schemas/`. Everyone on the team then uses the same schema version, and you update the copy when you upgrade Karu. The CLI tool from nuget.org has no schemas, so take them from a bundle of the same version.
3. Add `.vscode/settings.json` to the repository:

```jsonc
{
  "yaml.schemas": {
    ".karu/schemas/manifest.schema.json": ["**/app.yaml"],
    ".karu/schemas/app.schema.json": ["**/*.app.yaml"],
    ".karu/schemas/ui.schema.json": ["**/*.ui.yaml"],
    ".karu/schemas/scenarios.schema.json": ["**/*.scenarios.yaml"],
    ".karu/schemas/connectors.schema.json": ["infra/connectors.yaml"],
    ".karu/schemas/datasources.schema.json": ["infra/datasources.yaml"],
    ".karu/schemas/identity.schema.json": ["infra/identity.yaml"],
    ".karu/schemas/jobs.schema.json": ["infra/jobs.yaml"],
    ".karu/schemas/notifications.schema.json": ["infra/notifications.yaml"],
    ".karu/schemas/storage.schema.json": ["infra/storage/*.yaml"]
  },
  "yaml.yamlVersion": "1.2",
  "yaml.schemaStore.enable": false,
  "files.exclude": { "**/bin": true, "**/obj": true, "data": true }
}
```

The schemas check keywords and shapes. Errors that need the whole model, such as a reference to an entity that does not exist, show only in `karu validate`. A VS Code task can run it and put its output in the Problems panel; see [The application repository](build/app-repository.md).

## Upgrading

Unpack the new version next to the old one and change your `PATH`, or a symlink, to point at it. Copy the new `schemas/` into your repositories. Rebuild extensions against the packages of the same version. On a server, follow [Upgrading](host/upgrading.md).

For the CLI from nuget.org, run `dotnet tool update --global Karu.Cli --version <new version>`. In a repository with a tool manifest, run `dotnet tool update Karu.Cli --version <new version>` and commit `dotnet-tools.json`.
