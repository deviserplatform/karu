---
status: accepted
date: 2026-10-29
decision-makers: Karthick
---

# Buttons follow record state and role; reusable views; the UI file carries hints only

## Context and Problem Statement

The UI model is semantic and holds overrides only (ADR-0007). Two questions remained: which buttons does a page show, and how are lists such as "Drafts" and "Awaiting approval" defined? Listing buttons per page (`actions: [SubmitOrder]`) repeats what the model already knows, and the pilot model showed it also creates buttons that can never apply: a list built on a query of Submitted orders offered `SubmitOrder`, which works only on Draft orders. The same query also hid Draft orders from every page.

## Decision Drivers

* Convention first (design principle 4) and overrides only (ADR-0007)
* No dead buttons and no unreachable records
* Reuse, without a query and a page per state
* No logic in the UI file; no CSS classes (ADR-0008)
* Familiar to people who know platforms such as ServiceNow

## Considered Options

* Buttons derived from state and role, with hints only; named views
* Page-level lists of actions
* Scripted conditions on actions (the ServiceNow UI Action style)
* One query and one page per list

## Decision Outcome

Chosen option: "Buttons derived from state and role, with hints only; named views".

**Buttons.** For each record the renderer shows the create, edit, delete and command buttons that its state, the user's role and `availableWhen` (ADR-0023) allow: row buttons on lists, header buttons on the detail page. No page lists its buttons. A command with `input` opens a dialog built from that input. The detail page also draws the state machine as a progress bar and lists related records (child collections and reverse references). The server computes availability per record; the renderer only draws it.

**Hints.** A feature's `actions:` block carries hints by command and nothing else: `intent` (`primary`, `neutral`, `danger`), `confirm`, `placement` and `hidden`. They are semantic; the UI model carries no CSS classes.

**Views.** A list page can declare named filter presets: `views: { Drafts: { where: { status: Draft } } }`. A view uses the ADR-0002 condition grammar and may use only the page's `userFilters`, so the query engine's allow-list still holds. Navigation points at a page and a view: `{ page: OrderList, view: Drafts }`. An entity name in navigation means its default list page. One query serves a list page; queries for lookups, reports and related lists stay separate.

**Validation.** The validator checks that every view's fields are in the page's `userFilters`, that navigation targets exist, and that every `actions` hint names a command of the feature.

### Consequences

* Good, because no button is declared that cannot apply, and every state of a record is reachable through a view
* Good, because one query and page serve many views; fewer files and queries
* Good, because the UI file stays short and holds no logic
* Good, because a command's availability is defined once (ADR-0023) and drawn consistently
* Bad, because a BA has less per-page control over which buttons appear (`hidden` and `placement` hints cover the exceptions)
* Bad, because the server must compute availability for every record in a list
* Bad, because views can filter only on allowed user filters, so a view that needs another field requires adding it to `userFilters`

## Pros and Cons of the Options

### Buttons derived from state and role, with hints only; named views

* Good, because defaults do the work, as ADR-0007 intends
* Bad, because less per-page control

### Page-level lists of actions

* Good, because explicit per page
* Bad, because it repeats the model, drifts when states change, and allows actions that can never apply

### Scripted conditions on actions

* Good, because maximum flexibility
* Bad, because it becomes a hidden programming language (conditions expressed as scripts or formulas are how comparable platforms accumulated logic in their UI layer)

### One query and one page per list

* Good, because explicit
* Bad, because near-duplicate queries and pages for every state

## More Information

* Source: pilot-model review on 2026-10-29, design plan decision D24, [../design/karu-design-plan.md](../design/karu-design-plan.md). Needed by: Phase 2.
* Related: ADR-0007, ADR-0008, ADR-0018 (keys for view and command labels), ADR-0023.
* The design borrows ideas from ServiceNow (navigator modules that open a list with a saved filter, record progress bars, related lists) and Odoo and Salesforce equivalents. The comparison is from general knowledge, not from their current documentation.
* Open points: a default sort per view, count badges in navigation, user-saved personal views (not in MVP), and bulk actions on a selection (not in MVP).
