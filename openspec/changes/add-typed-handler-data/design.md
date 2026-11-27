# Design: add-typed-handler-data

## Context

- `IHandlerData` (`src/Karu.Extensions.Sdk/HandlerData.cs`): `Query(query, parameters, page, size)` returns `HandlerQueryResult(Rows, Total)`, rows being full records of the query's `from` entity with their live children; `Create(entity, values)` returns the id; `Run(command, id, input)`. Names may be qualified (`Catalogue.StockByProduct`) or local to the contract's feature.
- The runtime (`src/Karu.Data/Records/HandlerData.cs`) refuses a target not in the contract's `data:` lists, and `HandlerDataRules` checks the lists at load: a query must be a YAML query selecting `id`, a created entity a root, a command a custom command.
- The generator (`src/Karu.Extensions.Generator`) projects entities, value objects, commands, events and contracts per feature. For contracts it keeps only `HasData` (`Projection.cs`); it does not project queries. Views are `readonly partial struct`s over an `EntityRecord`; value objects have `<ValueObject>Value` records with `From(ValueRecord)` and `ToParts()`; child collections are read untyped.
- `FakeHandlerData` (`src/Karu.Extensions.Testing`) implements `IHandlerData` with the same grant check.
- The generator's consumers compile with the .NET 10 SDK; the generator tests use Roslyn 4.14 with `LanguageVersion.Preview`.

## Goals / Non-Goals

**Goals:**
- Compile-time checks of names, parameter and field types, and required values in handler data calls.
- Typed rows from handler data queries.
- No runtime change; the string API and test fakes keep working.

**Non-Goals:**
- A compile-time check that the calling contract declares the target (D2).
- Typed handler changes (`HandlerResult.Set`), subscriber writes or job contexts.
- Changing typed handler base signatures.
- Typed child collections on entity views (reads stay untyped, as today).
- Any YAML keyword.

## Decisions

### D1. Extension methods on `IHandlerData`, one per declared target

- For each feature, the generator emits `public static class <Feature>Data` in `Karu.Generated.<Feature>` with one extension method per target of that feature named in any supplied contract's `data:` list (local or qualified). A target declared by several contracts gets one method.
- Names: a query or command keeps its model name (`StockByProduct`, `ReserveStock`); a created entity is `Create<Entity>`.
- Each method calls the existing `IHandlerData` method with the qualified target name, so the runtime grant check and the nested-write behaviour are exactly today's.
- Rejected: a per-contract data object (shared helpers and shared handler classes cannot take it; ADR-0038), and methods for every target (most could never be called).

### D2. The grant stays a run-time check

The compiler cannot know which contract a shared helper runs under. A call that another contract declares compiles and is refused at run time for this one, with today's message. Removing the last declaration of a target removes its method, so a call nobody may make fails the build. No analyzer is added.

### D3. Queries

- Signature: `IReadOnlyList<<From>> <Query>(this IHandlerData data, <required params>, <optional params> = null)`.
- Parameter types: `string` → `string`, `int` → `int`, `decimal` → `decimal`, `bool` → `bool`, `date` → `DateOnly`, `datetime` → `DateTime`, `enum` → the generated enum, `ref:` → `long` (a record id). Optional parameters are nullable with `= null`; a null one is left out of the parameter dictionary (today a null becomes an empty string).
- Order: required parameters, then optional ones, each in declaration order. A rename breaks callers; reordering two same-typed required parameters in YAML would swap values, so the docs recommend named arguments for queries with more than one parameter of a type, and the KARUG003 check refuses two parameters whose C# names collide.
- Rows: every page, read at the runtime's maximum page size (100) through the new SDK `QueryAll`, each wrapped in the `from` entity's view (`Stock.Wrap(row)`). The paging loop is the sample's `Commerce.All`: stop when the rows reach `Total` or a page is empty.
- No paged variant is generated; `data.Query(...)` stays for paging.

### D4. Commands

- Signature: `void <Command>(this IHandlerData data, long id, <Command>Args? args = null)`, with no `args` parameter for a command that has no input fields.
- `<Command>Args` is a sealed class with one `init` property per input field (D6). Named `Args` to stay apart from the read-only `<Command>Input` view.

### D5. Creates

- Signature: `long Create<Entity>(this IHandlerData data, <Entity>Values values)`.
- `<Entity>Values` has one `init` property per stored field (D6), plus one property per child collection, `IReadOnlyList<<Child>Values>?`. A `<Child>Values` leaves out the child's owner reference, which the platform sets.
- Value fields take the existing `<ValueObject>Value` record; the conversion uses its `ToParts()`.

### D6. Write class members

- Types as in D3; a value field is `<ValueObject>Value`.
- `required` (C# `required` member, non-nullable) when the field is required in the model and has no default, and is not the ownership field or a snapshot (both may be supplied by trusted code but need not be, ADR-0031 and ADR-0034).
- Otherwise nullable; a null property is left out of the values, so the platform default or copy applies.
- Left out: computed fields, `id`, `deletedAt`.
- Each class has an internal `ToValues()` that builds the dictionary the SDK call takes: enums as their declared names, references as ids, value fields as parts, children as lists of dictionaries.
- Rejected: positional parameters (reordering YAML fields would silently swap same-typed values) and untyped holes for children and value fields.

### D7. Generator projection and diagnostics

- `Projection.ReadFeature` also reads `queries:` (name, `from`, `params`, and whether `select` has `id`) and the three `data:` lists of command handler contracts.
- A `data:` target resolves like `Projection.Qualified` does for handlers. A target in a feature that is not supplied is KARUG002 at the list entry, asking to supply its `.app.yaml`. A target that does not exist, a query without `id` or with `sql:`, a child entity or a standard command emits nothing for it; the loader's `HandlerDataRules` reports those.
- KARUG003 for a generated name that collides within a feature's `<Feature>Data` (a custom command `Create<Entity>` next to a created `<Entity>`), a generated class name that collides with an existing generated type, or two parameter or property names that map to the same C# name.
- Incremental behaviour as today: the projection stays value-equal, so an unchanged file reuses its parse.

### D8. SDK

- `HandlerDataExtensions.QueryAll(this IHandlerData data, string query, IReadOnlyDictionary<string, object?>? parameters = null)` returns `IReadOnlyList<EntityRecord>`, all pages (D3).
- No change to `IHandlerData`, `HandlerContext` or the wire format, so untyped extensions and existing fakes are untouched.

### D9. Sample migration

- All data calls become typed; query rows are read through views (`stock.OnHand`). Shared helpers keep `HandlerContext` parameters.
- The four `ById` query parameters typed `int` become `ref:` (D3 maps `int` to `int`, and record ids are `long`). If the loader refuses a `ref` parameter compared with `id`, the parameters stay `int` and the calls cast; group 5 records which.
  - Outcome (group 5): the loader refuses it (KARU325: "'id' is of type id and the parameter 'productId' refers to Catalogue.Product"), so the four parameters stay `int`. The calls cast with `checked((int)id)`, and the sample's fakes read those parameters with `Convert.ToInt64`, because a typed call passes an `int` where the string call passed a `long`. Letting a `ref` parameter compare with `id` would be a loader change and is left for a later change.
- Handlers may wrap their record with the entity view where that shortens reads; moving a handler to a typed base is not required.

## Risks / Trade-offs

- [More generated source per feature] → one method per declared target only; generated code stays in `obj/`.
- [Ambiguous calls when two imported features declare a target of the same name] → the caller names the class (`CatalogueData.StockByProduct(data, id)`); the docs say so.
- [Reading every page of a large query in a handler] → same as `Commerce.All` today; `Query` with paging stays available.
- [Roslyn 4.14 in tests] → the emitted code uses C# 11 features only (`required`, `init`), no C# 14 extension blocks.

## Migration Plan

Additive: existing extensions build unchanged and get extra generated members. A consumer that declared its own extension method with a generated name on `IHandlerData` gets an ambiguity error and renames it.

## Open Questions

- None blocking. ADR-0038 must be accepted before group 1 starts.
