# Proposal: add-stacked-sections

## Why

A detail page's section always renders as a two-column grid of full-width inputs. That works for record data, but not for short summaries that read top to bottom, such as an order's amounts: subtotal, total excluding VAT, VAT and total. In two columns they read left to right, then down, so the order is unclear. Full-width inputs also make a few short numbers look like a form to fill in.

## What Changes

- **UI file.** A section may declare `layout: stacked` (the default is `grid`). A stacked section shows one field per line, in a narrow column.
- **Checks.** Any other `layout` value is a schema error at the value that lists the allowed values. The JSON schema gains the key.
- **Metadata.** `UiSection` carries `layout` (`grid` or `stacked`). The create page keeps the layout of each section it copies.
- **Web.** The form-fields component renders a stacked section as a single column, capped at a compact width (`max-w-sm`). Grid sections are unchanged.
- **Docs.** `docs/guide/build/ui.md` documents the key.

## Decisions relied on

- ADR-0024 (UI actions and views): the UI file stays semantic. `stacked` names a reading order, not CSS.

## Models touched

- UI model: the new optional section key `layout`.
- Application model: none. Infrastructure model: none.
