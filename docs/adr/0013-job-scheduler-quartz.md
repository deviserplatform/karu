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
* Amended 2026-11-14 with change add-jobs-and-escalation: built is the in-process part with Quartz 4.7.3 (Apache-2.0) and its in-memory store. Jobs are declared in `infra/jobs.yaml` (`jobs` with `schedule: { cron }` and a `contract`; `contracts` of `kind: job` with `queries` and `commands` lists; the job runs as `System` and may use only the queries and commands its contract lists). The cron is Quartz's, with a leading seconds field, and is always UTC (the sample's `NightlyPremiumRefresh` is `'0 0 2 * * ?'`, 02:00 UTC). There is no overlap: each job is `[DisallowConcurrentExecution]` and the runner holds a per-job semaphore, so a second fire while a run is going is skipped. There is no catch-up: a misfire does nothing, and a fire that came due while the previous run was going is dropped. Every run is a `karu_job_run` row (`Running`, `Succeeded` or `Failed`, a short error summary, the model commit); a run the runtime left `Running` (a crash) is marked `Failed` at the next startup. The scheduler starts only when the model has a job or an approval step that escalates; the platform job `karu.ApprovalEscalation` runs every minute and leaves no row on a run that did nothing ([ADR-0025](0025-multi-step-approvals.md)). One `TimeProvider` serves Quartz and every service, so tests drive the clock. Still open: a persistent job store, clustering (several runtimes on one database would each run the in-memory schedule), catch-up of missed fires, an admin view or API for the run rows, a `System` requester (a job command cannot start an approval).
