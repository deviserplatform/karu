# approvals Spec Delta

## MODIFIED Requirements

### Requirement: Approval-gated publication sample
The backoffice sample SHALL start ProductApproval on creation in Draft, assign ManagerReview then FinanceReview (roles Manager and Finance, both any), and publish through System-only PublishProduct only after both. Rejection SHALL leave the product Draft, retaining the rejection comment in audit. The sample MUST document user provisioning, browser/API decisions and authorized cancellation.

#### Scenario: Publish only after approval
- **GIVEN** manager.dev and finance.dev have signed in and a Manager creates a valid sample product
- **WHEN** the Manager tries PublishProduct directly, approves ManagerReview, and Finance then approves FinanceReview
- **THEN** direct publication is 403 forbidden, the product stays Draft after ManagerReview, and becomes Active only after FinanceReview

#### Scenario: Reject without publication
- **GIVEN** a new Draft sample product and its Manager assignment
- **WHEN** the Manager rejects with a comment
- **THEN** the product remains Draft, the request is Rejected, the comment is auditable, and the record approvals API returns the rejected assignment with that comment

#### Scenario: Reject at Finance
- **GIVEN** a Draft sample product with approved ManagerReview and pending FinanceReview
- **WHEN** finance.dev rejects with a comment
- **THEN** the request is Rejected, the product remains Draft and the rejection comment is auditable

### Requirement: Escalating approval sample
The backoffice sample's `ManagerReview` step SHALL escalate after P2D to Admin, Admin SHALL be allowed to read
products, the dev identity SHALL have `owner.dev` with the single role Admin, and the rule `ProductApprovalOverdue`
SHALL tell the escalation approvers `Product {sku} ({name}) is overdue for approval`.

#### Scenario: Overdue product approval on the sample
- **GIVEN** the sample, manager.dev, owner.dev and finance.dev signed in, and a product created at a test clock time T
- **WHEN** the escalation job runs at T plus two days and one minute, and owner.dev approves
- **THEN** owner.dev has the notification `Product <sku> (<name>) is overdue for approval`, ManagerReview completes and FinanceReview becomes Requested while the product stays Draft; after finance.dev approves, the request completes and the product is Active

### Requirement: Approvals with provider users
Users signed in through the provider SHALL be assigned, notified, listed and allowed to decide exactly like dev users,
from their stored roles.

#### Scenario: Provider Manager approves
- **GIVEN** the sample with `--identity oidc`, persisted provider users with Manager and Finance roles, and another provider Manager who creates a product
- **WHEN** the Manager lists and approves ManagerReview, and the Finance user then lists and approves FinanceReview
- **THEN** both assignments are listed for their respective users, the product stays Draft after Manager and publishes after Finance, and each decision's audit names its persisted actor with publication attributed to the deciding Finance user

