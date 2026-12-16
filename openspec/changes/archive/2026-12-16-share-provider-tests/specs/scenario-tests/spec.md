## MODIFIED Requirements

### Requirement: Integration regression provider coverage
Implementation acceptance SHALL execute PostgreSQL regression coverage with its test connection configured. It MUST reject new skips and provider-disabled skips. Only the two explicitly pinned backend baseline exceptions in design D11 MAY remain; their exact names and counts MUST be reported rather than claiming zero skips.

#### Scenario: Preserve only the approved pinned baseline exceptions
- **GIVEN** the deliberately skipped `Karu.Tests.ApprovalCancellationTests.Reentry_after_out_of_band_exit_replaces_the_stale_pending_run_instead_of_failing`, run once by the SQLite and once by the PostgreSQL provider test project, from commit `bad8a8c`
- **WHEN** the full integration regression gate runs with `KARU_TEST_POSTGRES` configured and the server reachable
- **THEN** both exact exceptions may remain skipped, all other backend cases execute, and a new or provider-disabled skip fails acceptance without silently expanding this change to fix the separate stale-approval finding
