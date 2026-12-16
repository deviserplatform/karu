## ADDED Requirements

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
