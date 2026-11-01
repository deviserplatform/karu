# Spec Delta

## ADDED Requirements

### Requirement: Commands and state machines in the metamodel
The metamodel SHALL hold, per feature, its commands in declaration order (entity, kind, transition with field, from
states and to state, `availableWhen`, input fields, `sets`), and per entity its state machines, `readonlyWhen` and
field defaults. A state field MUST be read-only in the metamodel.

#### Scenario: Product lifecycle built
- **GIVEN** the pilot model with the Product lifecycle
- **WHEN** the metamodel is built
- **THEN** `Catalogue.Product` has one state machine on `status` with moves Draft → Active and Active → Discontinued, `status` is read-only with default `Draft`, and feature `catalogue` holds commands `PublishProduct` and `DiscontinueProduct` in that order

#### Scenario: Command with several sources
- **GIVEN** a command with `transition: { from: [Draft, Submitted], to: Cancelled }`
- **WHEN** the metamodel is built
- **THEN** the command's transition has from states Draft and Submitted and to state Cancelled on field `status`

### Requirement: Roles and permissions in the metamodel
The metamodel SHALL hold the manifest's roles in order, each entity's read, create, update and delete role lists, and
each command's role list, with an absent entry or list held as empty.

#### Scenario: Brand permissions
- **GIVEN** `permissions: { Brand: { read: [Sales, Manager], create: [Manager], update: [Manager] } }`
- **WHEN** the metamodel is built
- **THEN** `Catalogue.Brand` may be read by Sales and Manager, created and updated by Manager, and deleted by no role

### Requirement: Identity beside the application model
Building SHALL produce the development identity (each dev user's name and roles) as a structure separate from the
application metamodel, like the UI overrides. No application metamodel type MAY reference an identity type. A model
without `infra/identity.yaml` MUST have no identity.

#### Scenario: Pilot dev users
- **GIVEN** the pilot model with `infra/identity.yaml`
- **WHEN** the metamodel is built
- **THEN** the identity holds six dev users, and `manager.dev` has roles Manager and Sales

#### Scenario: Application model does not reference the identity
- **WHEN** the backend tests inspect the public types of the application metamodel
- **THEN** no property, constructor parameter or method of them uses an identity type
