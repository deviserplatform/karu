# ui-metadata Spec Delta

## MODIFIED Requirements

### Requirement: Who sees My approvals
Metadata SHALL include My approvals only when the model declares an approval and the caller holds the role of a role step, any step uses a resolver, or the caller is unrestricted. Otherwise neither the page nor its group MUST appear.

#### Scenario: Warehouse sees no My approvals
- **GIVEN** the pilot model, whose approval steps need Manager and Finance, and a caller with role Warehouse
- **WHEN** the caller requests metadata
- **THEN** there is no page `karu.MyApprovals` and no `Approvals` navigation group

#### Scenario: Resolver step
- **GIVEN** a model whose approval has a step with `approvers: { resolver: AccountManagerOf }`, and a caller with role Sales only
- **WHEN** the caller requests metadata
- **THEN** metadata includes `karu.MyApprovals` and its navigation group

#### Scenario: Model without approvals
- **GIVEN** a model that declares no approvals
- **WHEN** an unrestricted caller requests metadata
- **THEN** there is no page `karu.MyApprovals` and no `Approvals` group

#### Scenario: Finance sees My approvals
- **GIVEN** the pilot sample and a caller with role Finance
- **WHEN** metadata is requested
- **THEN** My approvals and the product detail approvals are visible, with FinanceReview declared and Finance allowed to read products

### Requirement: Approvals block content
An `approvals` block SHALL carry `dataEndpoint`, `title`, `columns`, `definitions` (name, label, entity, detailPage, steps with name and label), `decisions` (`Approved` intent primary, `Rejected` intent danger, each with one optional string input `comment` of at most 2000 characters) and `statuses` with labels. It MUST hold no CSS class.

#### Scenario: Product approval labels
- **GIVEN** the backoffice sample with ManagerReview followed by FinanceReview
- **WHEN** a Manager requests metadata for the pilot model
- **THEN** the definitions of `karu.MyApprovals` hold `Catalogue.ProductApproval` with label key `catalogue.approvals.ProductApproval` text `Product approval`, entity `Catalogue.Product`, detailPage `ProductDetail`, and ordered steps `ManagerReview` (key `catalogue.approvals.ProductApproval.steps.ManagerReview`, text `Manager review`) and `FinanceReview` (key `catalogue.approvals.ProductApproval.steps.FinanceReview`, text `Finance review`)

#### Scenario: Decisions with a comment
- **GIVEN** the backoffice sample's approval definition
- **WHEN** a Manager requests metadata for the pilot model
- **THEN** the decisions are `Approved` with label text `Approve` and `intent: primary` and `Rejected` with label text `Reject` and `intent: danger`, each with input field `comment` of type `string` with `maxLength: 2000` and no `required`

#### Scenario: My approvals columns
- **GIVEN** the backoffice sample's approval definition
- **WHEN** a Manager requests metadata for the pilot model
- **THEN** the columns of `karu.MyApprovals` are `record`, `definition`, `stepName` and `requestedAt` with label texts `Record`, `Approval`, `Step` and `Requested`, and `requestedAt` has type `datetime`

