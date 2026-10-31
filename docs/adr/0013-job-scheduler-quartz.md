---
status: accepted
date: 2026-10-27
decision-makers: Karthick
---

# Use Quartz.NET as the job scheduler

## Context and Problem Statement

Scheduled jobs are declared in the infrastructure model and implemented as C# extensions. The runtime needs a scheduler.

## Decision Drivers

* Open-source licence without paid tiers
* Persistent job stores for SQLite, PostgreSQL and SQL Server
* Clustering for later containers
* Misfire handling

## Considered Options

* Quartz.NET
* Hangfire
* A hosted service

## Decision Outcome

Chosen option: "Quartz.NET". Its Apache 2.0 licence suits the open-source plan, persistent job stores cover all target databases, and clustering is ready for containers. YAML schedules map to Quartz triggers.

### Consequences

* Good, because persistence, misfire handling and clustering come built in
* Bad, because Quartz's cron format adds a seconds field, which YAML schedules and docs must account for

## Pros and Cons of the Options

### Quartz.NET

* Good, because Apache 2.0, persistent stores, clustering

### Hangfire

* Bad, because built mainly for background job queues
* Bad, because advanced features sit in a paid Pro tier, excluded by the open-source-only rule

### A hosted service

* Bad, because misfire handling, persistence and clustering would be rebuilt

## More Information

* Source: design plan decision D13, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 4.
