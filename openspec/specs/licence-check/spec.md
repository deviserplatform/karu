# licence-check Specification

## Purpose
Fails the build when any NuGet or npm dependency, direct or transitive, carries a licence that is not on the project's open-source allow list and has no named, justified exception.

## Requirements

### Requirement: Allow list format
`tools/licences.allow.txt` SHALL hold one entry per line; blank lines and lines starting with `#` are ignored. A plain line is an allowed SPDX licence id (matched case-insensitively). A line `exception: <nuget|npm> | <package> | <licence as reported> | <reason>` allows that one package under exactly that reported licence. An exception with an empty reason, an unknown ecosystem or a malformed line MUST fail the check naming the line number.

#### Scenario: Shipped allow list
- **GIVEN** the committed `tools/licences.allow.txt`
- **WHEN** a test reads it
- **THEN** its SPDX ids are exactly MIT, Apache-2.0, BSD-2-Clause, BSD-3-Clause, ISC, 0BSD and PostgreSQL, and every exception line has a non-empty reason

#### Scenario: Exception without a reason
- **GIVEN** an allow list whose line 12 is `exception: npm | left-pad | WTFPL |`
- **WHEN** the licence check runs with it
- **THEN** it exits 1 naming line 12 and the missing reason, and checks no package

### Requirement: NuGet packages checked
The check SHALL read `obj/project.assets.json` of every project in `Karu.slnx` and of every project those reference, and check every library of type `package` there, direct and transitive. It reads the licence from the package's `.nuspec` in the package folders the assets file names. A missing assets file or `.nuspec` MUST fail, telling the user to run `dotnet restore Karu.slnx`.

#### Scenario: Transitive package with a disallowed licence
- **GIVEN** a fixture solution whose project depends on package A, which depends on package B 2.1.0 whose `.nuspec` declares licence expression `GPL-3.0-only`
- **WHEN** the licence check runs on the fixture
- **THEN** it exits 1 with a line naming `nuget`, `B`, `2.1.0` and `GPL-3.0-only`

#### Scenario: Not restored
- **GIVEN** a fixture solution with a project that has no `obj/project.assets.json`
- **WHEN** the licence check runs on the fixture
- **THEN** it exits 1 naming the project and telling the user to run `dotnet restore Karu.slnx`

### Requirement: npm packages checked
The check SHALL read `package.json` of every installed package under `web/node_modules`, including scoped packages and packages nested in other packages' `node_modules` at any depth. The app's own `web/package.json` is not checked. A missing `web/node_modules` MUST fail, telling the user to run `npm ci` in `web/`.

#### Scenario: Nested package with a disallowed licence
- **GIVEN** a fixture whose `web/node_modules/a/node_modules/@s/b/package.json` declares version `1.0.0` and licence `SSPL-1.0`
- **WHEN** the licence check runs on the fixture
- **THEN** it exits 1 with a line naming `npm`, `@s/b`, `1.0.0` and `SSPL-1.0`

#### Scenario: npm not installed
- **GIVEN** a fixture without `web/node_modules`
- **WHEN** the licence check runs on the fixture
- **THEN** it exits 1 telling the user to run `npm ci` in `web/`

### Requirement: Licence expressions
A package SHALL pass when its licence is an SPDX expression satisfied by the allowed ids: `OR` needs one allowed side, `AND` needs both, parentheses group, and `X WITH Y` passes only when the whole term is listed. Otherwise it passes only through an exception matching its ecosystem, name and reported licence. A licence that is missing, `UNLICENSED`, `SEE LICENSE IN ...`, a file or a URL is reported as found and fails without an exception.

#### Scenario: Dual licence
- **GIVEN** a package with licence `(MIT OR GPL-3.0-only)`
- **WHEN** the licence check runs
- **THEN** the package passes

#### Scenario: Conjunctive licence
- **GIVEN** a package with licence `(Apache-2.0 AND BSD-3-Clause)`
- **WHEN** the licence check runs
- **THEN** the package passes

#### Scenario: Licence URL only
- **GIVEN** a NuGet package whose `.nuspec` has only `<licenseUrl>https://example.org/l.txt</licenseUrl>`
- **WHEN** the licence check runs without an exception for it
- **THEN** it fails naming the package, its version and `url:https://example.org/l.txt`

#### Scenario: Exception applies to its exact licence only
- **GIVEN** an exception `exception: npm | caniuse-lite | CC-BY-4.0 | browser data`, and caniuse-lite now reports `CC-BY-SA-4.0`
- **WHEN** the licence check runs
- **THEN** it fails naming caniuse-lite and `CC-BY-SA-4.0`

### Requirement: Licence check output
`dotnet run tools/licence-check.cs` SHALL run from the repository root, accept `--root <dir>` to check another tree, and use no package beyond the .NET SDK. It MUST print one line per failing package (`<ecosystem> <name> <version>: licence '<licence>' is not allowed`) and exit 1 on any failure, else print the number of NuGet and npm packages checked and exit 0. An exception matching no installed package is printed as a warning.

#### Scenario: Repository passes
- **GIVEN** the repository after `dotnet restore Karu.slnx` and `npm ci` in `web/`
- **WHEN** `dotnet run tools/licence-check.cs` runs
- **THEN** it exits 0 and prints the counts of NuGet and npm packages checked

#### Scenario: Unused exception
- **GIVEN** an allow list with an exception for an npm package that is not installed
- **WHEN** the licence check runs and every package passes
- **THEN** it exits 0 and prints a warning naming the unused exception

### Requirement: SQL Server driver exception
Microsoft's SQL Server driver is the one named exception to the open-source rule. `tools/licences.allow.txt` SHALL
hold exactly one exception line for it: `Microsoft.Data.SqlClient.SNI.runtime` under `file:LICENSE.txt`, with a reason.
Every other package the driver brings in MUST pass under a plain allowed licence, and no exception names a publisher or
a package pattern.

#### Scenario: Shipped exceptions include the SNI line
- **GIVEN** the committed `tools/licences.allow.txt`
- **WHEN** a test reads it
- **THEN** it holds `exception: nuget | Microsoft.Data.SqlClient.SNI.runtime | file:LICENSE.txt | ...` with a non-empty reason, and no other exception mentions `Microsoft.Data.SqlClient`

#### Scenario: Driver packages checked
- **GIVEN** a restored solution that includes the SQL Server provider
- **WHEN** `dotnet run tools/licence-check.cs` runs
- **THEN** it exits 0, and `Microsoft.Data.SqlClient` and `Microsoft.Bcl.Cryptography` pass as MIT
