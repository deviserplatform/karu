---
status: proposed
date: 2026-11-27
decision-makers: Karthick
---

# Typed handler data: generated calls for the declared data targets

## Context and Problem Statement

A command handler reads queries, creates root records and runs custom commands through `IHandlerData` (`context.Data`). The contract's `data:` lists (`queries`, `creates`, `commands`) say which targets it may use, and the runtime refuses any other (`HandlerData.Require`). So the lists are a permission boundary and stay.

The calls are strings and hand-built dictionaries:

```csharp
var stock = Commerce.One(context, "Catalogue.StockByProduct", ("productId", product.Key));
context.Data.Run("Catalogue.ReserveStock", stock.Id!.Value, Commerce.Values(("quantity", quantity)));
context.Data.Create("Reservation", Commerce.Values(("order", orderId), ("stock", stock.Id), ("quantity", quantity)));
```

A misspelt query, parameter, command, input or field name, or a value of the wrong type, fails only when the handler runs. The rows come back untyped (`stock.Get<int>("onHand")`). ADR-0004 (D4) generated typed views for records, inputs and contract bases, and its follow-up left writes out ("no write builders"). ADR-0035 kept command chaining in C# on the promise that typed handler data would make those handlers cheaper and type-checked.

How should handler code call its data targets with compile-time checks?

## Decision Drivers

* A renamed or retyped query, parameter, command, input or field breaks the extension build, not production (ADR-0004)
* The `data:` lists stay the permission boundary, checked at run time
* Shared helpers keep working: the sample's `Orders.Reserve` is called from three handlers with different `data:` lists, and five stock contracts share one handler class
* Untyped handler bases keep working, and the string calls keep working
* No YAML change; generated source is never committed

## Considered Options

* Per-feature extension methods on `IHandlerData` for every target that some contract's `data:` list declares, with generated value types for inputs and new records
* A per-contract data object holding only that contract's targets
* Per-feature extension methods for every query, custom command and root entity, declared or not
* Keep the string API

## Decision Outcome

Chosen option: "Per-feature extension methods for the declared targets".

* For each target named in at least one supplied contract's `data:` list, the generator emits one extension method on `IHandlerData` in the target feature's namespace: `data.StockByProduct(productId)` returns the rows as the `from` entity's typed view, `data.ReserveStock(id, new() { Quantity = 2 })` runs the command, `data.CreateReservation(new() { Order = id, Stock = stockId, Quantity = 2 })` creates the record and returns its id.
* Command inputs and new records are generated classes with `init` properties (`ReserveStockArgs`, `ReservationValues`). A field the model requires is a C# `required` member, so a missing value, a renamed field and a wrong type are compile errors, and reordering YAML fields changes nothing.
* The runtime is unchanged: the generated method calls the existing `Query`, `Create` or `Run`, so the per-contract `data:` check still runs, and the test fakes (`FakeHandlerData`) work unchanged.
* The ADR-0004 follow-up's "no write builders" is amended for handler data only. Handler changes (`HandlerResult.Set`) and subscriber writes stay as they are.

### Consequences

* Good, because every name and value in a data call is checked by the compiler, and query rows are typed views.
* Good, because the `data:` list now does two jobs: it grants the target and it makes the typed call exist. Removing the last grant of a target removes its method, so a call that would fail at run time fails the build.
* Good, because the methods hang off `IHandlerData`, so shared helpers, untyped handler bases and test fakes need no change.
* Bad, because the compiler cannot tell which contract a helper runs under: a call that some other contract declares compiles, and the runtime still refuses it for this one, as today.
* Bad, because two features with a target of the same name, imported together with `using`, make an ambiguous call. The caller then names the class (`CatalogueData.StockByProduct(data, id)`), which is standard C#.
* Bad, because more generated source: one method per declared target and one class per declared command or created entity, plus their child and value types.

### Confirmation

Generator tests compile and run each call against `FakeHandlerData` and the real runtime; a rename of a query parameter, command input or entity field breaks a consumer build; the ecommerce sample's handlers use only typed calls.

## Pros and Cons of the Options

### A per-contract data object

`PlaceOrderData` with exactly the targets of `PlaceOrder`'s list, passed to the typed handler base.

* Good, because the compiler also checks the grant per contract.
* Bad, because shared helpers cannot take it: `Orders.Reserve` would need one overload per contract, or generic constraints over generated interfaces.
* Bad, because it works only with typed handler bases, and the sample's shared handler classes (`BalanceHandler`, `ReservationHandler`, `RefundHandler`) cannot use those (one generated base per contract).
* Bad, because it changes the signature of existing typed bases.

### Every target, declared or not

* Good, because the generated API does not depend on the `data:` lists.
* Bad, because it generates a method for every query and command, most of which no handler may call, and a call compiles that no contract can ever make.

### Keep the string API

* Good, because nothing new to build.
* Bad, because the ADR-0035 promise is not kept, and every data error stays a run-time error.

## More Information

* Amends the ADR-0004 follow-up (design plan D4): typed writes are generated for handler data inputs and new records.
* The string calls of `IHandlerData` stay supported; job contexts (`JobContext.Query`, `Run`) are out of scope.
* Related: [ADR-0004](0004-extension-model-data-access.md), [ADR-0015](0015-references-by-name.md), [ADR-0035](0035-command-cascades.md), [ADR-0030](0030-named-field-types-and-shorthand.md).
* Change: add-typed-handler-data.
