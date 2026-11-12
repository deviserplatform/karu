# ui-metadata (delta)

## ADDED Requirements

### Requirement: My notifications page in metadata
When the model declares a notification rule, metadata SHALL carry the platform page `karu.MyNotifications`: template
`notifications`, route `notifications`, title key `karu.pages.MyNotifications` text `My notifications`,
`isDefault: true`, no `entity`, `dataEndpoint` `/api/notifications`. It SHALL follow the feature pages and precede
`karu.MyApprovals`, and MUST NOT appear in navigation.

#### Scenario: Sample metadata for a Manager
- **GIVEN** the sample with `ProductAwaitsApproval` and a caller with roles Manager and Sales
- **WHEN** the caller requests metadata
- **THEN** the page before `karu.MyApprovals` is `karu.MyNotifications` with route `notifications`, no navigation item names it, the last page is still `karu.MyApprovals`, and the start route is still `catalogue/product`

#### Scenario: Caller without approvals
- **GIVEN** the sample and a caller with role Warehouse
- **WHEN** the caller requests metadata
- **THEN** the last page is `karu.MyNotifications` and there is no `Approvals` navigation group

### Requirement: Notifications block in metadata
When the model declares a notification rule, metadata SHALL carry a top-level `notifications` object with `page`
(`karu.MyNotifications`), `unreadEndpoint` (`/api/notifications/unread`) and `readAllEndpoint`
(`/api/notifications/read-all`), for every caller. A model without rules MUST have neither the block nor the page, and
its metadata MUST stay byte-identical.

#### Scenario: Model without rules
- **GIVEN** a model that declares no notification rule
- **WHEN** an unrestricted caller requests metadata
- **THEN** there is no `notifications` key and no page `karu.MyNotifications`

#### Scenario: Block keys
- **GIVEN** the sample
- **WHEN** metadata is requested
- **THEN** `notifications` is `{ "page": "karu.MyNotifications", "unreadEndpoint": "/api/notifications/unread", "readAllEndpoint": "/api/notifications/read-all" }`, after `pages`
