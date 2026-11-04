## MODIFIED Requirements

### Requirement: Roles and permissions in the metamodel
The metamodel SHALL hold the manifest's roles in order, each entity's read, create, update and delete role lists, and
each command's role list, with an absent entry or list held as empty. System-only commands SHALL be represented distinctly from user roles, and System MUST NOT enter the application's role list.

#### Scenario: Brand permissions
- **GIVEN** `permissions: { Brand: { read: [Sales, Manager], create: [Manager], update: [Manager] } }`
- **WHEN** the metamodel is built
- **THEN** `Catalogue.Brand` may be read by Sales and Manager, created and updated by Manager, and deleted by no role

## ADDED Requirements

### Requirement: Approvals in the metamodel
The immutable application metamodel SHALL hold per feature its approval definitions in declaration order, resolved entity and state field, trigger state, ordered steps, typed when conditions, role or resolver reference, threshold rule and completion commands/input bindings. It SHALL expose registry rename hints on entities and definitions and the approverResolver contract kind, without referencing UI or infrastructure identity types.

#### Scenario: Approval definition built
- **GIVEN** a valid ProductApproval on Product with trigger Draft, a Manager any step and System completion commands
- **WHEN** the metamodel is built
- **THEN** it exposes the qualified definition and command names, status as the trigger field and ordered step data with no YAML nodes needed by the engine

#### Scenario: Resolver kind and layer boundary
- **GIVEN** a step using a valid same-feature approverResolver contract with Product input
- **WHEN** metamodel tests inspect the built definition and public types
- **THEN** the resolver reference resolves to that kind and entity, and no application type references runtime dev identity or UI override types
