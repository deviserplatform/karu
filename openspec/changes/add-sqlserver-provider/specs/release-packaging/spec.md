## ADDED Requirements

### Requirement: SQL Server driver terms in Windows bundles
The `win-x64` and `win-arm64` bundles contain the native SQL Server driver library. They SHALL hold its licence terms
unchanged, as `Microsoft.Data.SqlClient.SNI.LICENSE.txt` next to `LICENSE`, copied from the restored
`Microsoft.Data.SqlClient.SNI.runtime` package. The other bundles MUST NOT hold that file. The bundle smoke test MUST
check both.

#### Scenario: Windows bundle
- **GIVEN** a release of version `1.0.0`
- **WHEN** the `win-x64` bundle is built
- **THEN** `karu-1.0.0-win-x64/Microsoft.Data.SqlClient.SNI.LICENSE.txt` is byte for byte the package's `LICENSE.txt`, and the smoke test passes

#### Scenario: Linux bundle
- **GIVEN** the same release
- **WHEN** the `linux-x64` bundle is built
- **THEN** it holds no `Microsoft.Data.SqlClient.SNI.LICENSE.txt`, and the smoke test passes
