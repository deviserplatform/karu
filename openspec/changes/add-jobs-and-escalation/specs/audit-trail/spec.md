# Spec Delta

## MODIFIED Requirements

### Requirement: Actors
An entry's actor SHALL be `User` with the user id when the caller is a signed-in persisted user, `System` with the
initiating user (if any) for platform-run completions, `System` without a user for commands run by a scheduled job
and their subscribers' writes, and `Unidentified` without a user otherwise. Writing an entry MUST NOT create a user
row.

#### Scenario: Approval completion
- **WHEN** a Manager approves ProductApproval and `PublishProduct` runs
- **THEN** its entry has actor kind `System`, the deciding Manager's user id and command `Catalogue.PublishProduct`

#### Scenario: No signed-in user
- **GIVEN** a model without roles, so access checks are off
- **WHEN** an anonymous caller creates a record
- **THEN** its entry has actor kind `Unidentified`, no user, and no `karu_user` row is created

#### Scenario: Job command
- **GIVEN** the sample job `RefreshPremiumFlags`
- **WHEN** it runs `Catalogue.RefreshPremium` on product 7
- **THEN** the entry has action `Command`, command `Catalogue.RefreshPremium`, actor kind `System` and no user
