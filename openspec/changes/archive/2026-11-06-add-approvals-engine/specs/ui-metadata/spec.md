## MODIFIED Requirements

### Requirement: Record actions in metadata
List and detail pages SHALL carry `recordActions`: the record actions of the page's entity that the caller's roles
allow, in the `_actions` order. Each has `name` (`update`, `delete` or a command name), `label`, and the hints `intent`,
`confirm` and `hidden` when given. A command with `input` carries `input` as form fields. System-only commands MUST be absent for every user caller.

#### Scenario: Manager actions on products
- **GIVEN** the pilot model and a caller with roles Manager and Sales
- **WHEN** the caller requests metadata
- **THEN** `ProductDetail` has `recordActions` `update`, `DiscontinueProduct` (`intent: danger`, `confirm: true`), and `RepriceProduct`, and no `delete`, `PublishProduct` or System-only rejection command

#### Scenario: Input fields
- **GIVEN** a command `CancelOrder` with `input: { reason: { type: string, required: true, max: 200 } }`
- **WHEN** metadata is requested by a caller allowed to run it
- **THEN** its record action has `input` with one field `reason`, `required: true` and `maxLength: 200`

#### Scenario: Labels of standard actions
- **WHEN** metadata is requested for a caller allowed to update and delete brands
- **THEN** `BrandDetail` has record actions `update` with label key `karu.actions.update` and text `Edit`, and `delete` with key `karu.actions.delete` and text `Delete`
