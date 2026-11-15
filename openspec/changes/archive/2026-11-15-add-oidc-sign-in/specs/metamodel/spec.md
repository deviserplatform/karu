## MODIFIED Requirements

### Requirement: Identity beside the application model
Building SHALL produce the identity (each dev user's name and roles, and the provider with its lookups, claims and
claim mapping) as a structure separate from the application metamodel, like the UI overrides. No application metamodel
type MAY reference an identity type. A model without `infra/identity.yaml` MUST have no identity.

#### Scenario: Pilot dev users
- **GIVEN** the pilot model with `infra/identity.yaml`
- **WHEN** the metamodel is built
- **THEN** the identity holds seven dev users, `manager.dev` has roles Manager and Sales, and the provider reads `authority` from the setting `Identity:Authority` and `clientSecret` from the secret `KARU_OIDC_CLIENT_SECRET`

#### Scenario: Application model does not reference the identity
- **WHEN** the backend tests inspect the public types of the application metamodel
- **THEN** no property, constructor parameter or method of them uses an identity type

## ADDED Requirements

### Requirement: Provider without dev users
A model whose `infra/identity.yaml` declares only `provider` SHALL build an identity with no dev users and that
provider; a model declaring only `devIdentity` SHALL build an identity without a provider.

#### Scenario: Provider only
- **GIVEN** a fixture with roles and an identity file holding only a provider with `claimMapping: MapGroups`
- **WHEN** the metamodel is built
- **THEN** the identity has no dev users and its provider's claim mapping is `MapGroups`
