# business-rules Specification

## Purpose
Lets entities and commands enforce checks written in C#. The checks run on the server for every client, in the save's
transaction. Each failure is reported at the field it concerns, in the existing error body.

## Requirements

### Requirement: Rules on entities and commands
An entity and a command MAY declare `rules`, a list of rule contracts. Each item MUST name a rule whose input is that
entity, or the command's `on` entity. An item that names nothing (did-you-mean), names a calculation, names a rule on
another entity, or repeats an earlier item MUST be KARU904. `rules` on a `kind: delete` command MUST be KARU904.

#### Scenario: Entity rules load
- **GIVEN** Product with `rules: [PremiumNeedsWarranty]` and that rule on Product
- **WHEN** the metamodel is built
- **THEN** `Catalogue.Product` has rules `Catalogue.PremiumNeedsWarranty`

#### Scenario: Rule on another entity
- **GIVEN** Brand with `rules: [PremiumNeedsWarranty]`, a rule on Product
- **WHEN** the model is loaded
- **THEN** loading fails with KARU904 at `PremiumNeedsWarranty`, saying its input is `Catalogue.Product`, not `Catalogue.Brand`

#### Scenario: Calculation listed as a rule
- **GIVEN** Product with `rules: [IsPremium]`, a calculation
- **WHEN** the model is loaded
- **THEN** loading fails with KARU904 at `IsPremium`, saying `rules` names rules only

#### Scenario: Rules on a delete command
- **GIVEN** a command `{ on: Product, kind: delete, rules: [PremiumNeedsWarranty] }`
- **WHEN** the model is loaded
- **THEN** loading fails with KARU904 at `rules`, saying delete commands take no rules yet

### Requirement: When rules run
On create and update, the entity's rules SHALL run, then the rules of an explicit `kind: create` or `kind: update`
command. On a custom command, the entity's rules and then the command's SHALL run. Rules run in declaration order
after the field checks and calculations, in the save's transaction. All rules run, and their errors are collected.

#### Scenario: Entity rule on create
- **WHEN** a client posts a Product with price `1500.00` and warrantyMonths 6
- **THEN** the response is 422 with `{ "field": "warrantyMonths", "code": "rule", "message": "Premium products need at least 12 warranty months." }`, and no product is stored

#### Scenario: Entity rule on update
- **GIVEN** product 7 with price `1500.00` and warrantyMonths 24
- **WHEN** a client updates it with warrantyMonths 6
- **THEN** the response is 422 with the `rule` error on `warrantyMonths`, and product 7 is unchanged

#### Scenario: Command rule
- **GIVEN** a command `PublishProduct` with `rules: [HasDescription]`, a rule that fails when `name` is shorter than 3 characters
- **WHEN** a client runs it on a Draft product named `TV`
- **THEN** the response is 422 with the rule's error on `name`, and the product stays Draft

#### Scenario: Field errors stop before rules
- **WHEN** a client posts a Product without `name` and with price `1500.00` and warrantyMonths 6
- **THEN** the response is 422 with only the `required` error on `name`, and no rule is invoked

#### Scenario: Errors of several rules
- **GIVEN** Product with two rules that both fail
- **WHEN** a client posts a Product
- **THEN** the 422 body holds the errors of both rules, in rule order

### Requirement: Rule errors in the error body
Rule errors SHALL use the existing error body with code `rule`: a field error carries the field name, and a
record-level error has field null. Create and update return 422. A command returns 422 like an invalid input. Errors
MUST keep the rules' order. They never mix with field errors, because rules run only when the field checks pass.

#### Scenario: Record-level error
- **GIVEN** a rule that fails with a message and no field
- **WHEN** a client saves a record it checks
- **THEN** the response is 422 with one error whose `field` is null and whose `code` is `rule`

### Requirement: Extension failures
When an extension fails during a save or a read (an exception, an error on an unknown field, or a result that does not
fit), the request MUST be rolled back and answered with 500. The body is one error with field null, code
`extensionFailed` and the message `<Contract> failed.`. The details MUST be logged and never sent to the client.

#### Scenario: Calculation throws
- **GIVEN** a stored calculation that throws `InvalidOperationException("boom")`
- **WHEN** a client posts a record of its entity
- **THEN** the response is 500 with `{ "field": null, "code": "extensionFailed", "message": "Catalogue.IsPremium failed." }`, nothing is stored, the log holds `boom`, and the body does not

### Requirement: Same rule results on every provider
Rules and calculations SHALL give the same responses on SQLite and PostgreSQL. A rejected save MUST leave no row
behind on either provider.

#### Scenario: Rejected create on PostgreSQL
- **GIVEN** the PostgreSQL data source
- **WHEN** a client posts a Product that breaks `PremiumNeedsWarranty`
- **THEN** the response equals the SQLite response, and the product table holds no new row
