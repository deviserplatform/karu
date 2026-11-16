# Spec Delta

## MODIFIED Requirements

### Requirement: Job references checked at load
A job's `contract` MUST name a contract of the file; a contract no job names MUST be a warning. Every listed query
MUST be a named YAML query without required parameters, and every listed command a custom command, both written
`Feature.Name`. Every listed command MUST have exactly `[System]` permission and MUST NOT be an approval's `onApproved`
or `onRejected` command. Violations are KARU710 errors at the value.

#### Scenario: Unknown query with suggestion
- **GIVEN** a contract listing `Catalogue.ActiveProduct`
- **WHEN** the model loads
- **THEN** KARU710 at that item says no query `Catalogue.ActiveProduct` exists and suggests `Catalogue.ActiveProducts`

#### Scenario: Command a user may run
- **GIVEN** a contract listing `Catalogue.DiscontinueProduct`, whose permission is `[Manager]`
- **WHEN** the model loads
- **THEN** KARU710 at that item says a job runs commands as System and the command needs exactly `[System]` permission

#### Scenario: Approval completion command
- **GIVEN** a contract listing `Catalogue.PublishProduct`, the `onApproved` command of `ProductApproval`
- **WHEN** the model loads
- **THEN** KARU710 at that item says the command completes `Catalogue.ProductApproval` and only the approval may run it

#### Scenario: Unqualified name
- **GIVEN** a contract listing `ActiveProducts`
- **WHEN** the model loads
- **THEN** KARU710 at that item says names in `infra/jobs.yaml` are written `Feature.Name` and suggests `Catalogue.ActiveProducts`

#### Scenario: Unused contract
- **GIVEN** a contract that no job names
- **WHEN** the model loads
- **THEN** loading succeeds with a KARU710 warning naming the contract

#### Scenario: Sql query listed
- **GIVEN** a contract listing `Catalogue.BrandSummary`, a sql query
- **WHEN** the model loads
- **THEN** KARU710 at that item says a job cannot run sql queries yet

#### Scenario: Query with a required parameter
- **GIVEN** a contract listing a query whose parameter `brand` is required
- **WHEN** the model loads
- **THEN** KARU710 at that item says a job passes no parameters, so it cannot run a query with the required parameter `brand`; an optional parameter is left out
