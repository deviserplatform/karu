---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# External OpenID Connect provider plus a development-only fake identity

## Context and Problem Statement

The MVP needs authentication and role mapping. The infrastructure model binds the identity port to an adapter.

## Decision Drivers

* Avoid security work that would be thrown away later
* Simple local runs
* Standard ASP.NET Core support

## Considered Options

* The organisation's OpenID Connect provider plus a development-only fake identity
* Local accounts

## Decision Outcome

Chosen option: "The organisation's OpenID Connect provider plus a development-only fake identity". ASP.NET Core's standard OpenID Connect handler covers most providers. The fake (fixed users and roles from YAML) keeps local runs simple and is refused outside development.

### Consequences

* Good, because no password storage, resets or MFA to build
* Good, because simple local development
* Bad, because the fake identity must be reliably refused outside development

## Pros and Cons of the Options

### The organisation's OpenID Connect provider plus a development-only fake identity

* Good, because standard handler
* Good, because no credential storage

### Local accounts

* Bad, because password storage, resets and MFA are security work thrown away later

## More Information

* Source: design plan decision D12, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 4.
* Open detail: the concrete provider is still to be named.
