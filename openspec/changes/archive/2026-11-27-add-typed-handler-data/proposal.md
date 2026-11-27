# Proposal: add-typed-handler-data

Implementation order: change 7 of the vocabulary plan, the last one. After add-reference-snapshot (archived); change 6, add-command-cascades, was rejected (ADR-0035) on the promise of this change. Independent of add-yaml-row-filters.

## Why

Command handlers reach other data through `IHandlerData`: `Query`, `Create` and `Run`, by name, with values in dictionaries. The contract's `data:` lists grant the targets, and the runtime refuses anything else (`HandlerData.Require`), so the lists are a permission boundary. But writing them buys the developer nothing at compile time:

```csharp
var stock = Commerce.One(context, "Catalogue.StockByProduct", ("productId", product.Key));
if ((long)stock.Get<int>("onHand") - stock.Get<int>("reserved") < quantity) throw Commerce.Refuse("Insufficient stock.");
context.Data.Run("Catalogue.ReserveStock", stock.Id!.Value, Commerce.Values(("quantity", quantity)));
context.Data.Create("Reservation", Commerce.Values(("order", orderId), ("stock", stock.Id), ("quantity", quantity)));
```

A misspelt query, parameter, command, input or field name, or a value of the wrong type, fails only when the handler runs. In the ecommerce sample's `Commerce.cs` (455 lines) there are 16 string `Run`/`Create` calls, 11 string queries through the `Commerce.All`/`Commerce.One` helpers, 15 hand-built `Commerce.Values(...)` dictionaries and 52 string-keyed `Get<T>`/`Ref` reads. The generator already gives typed views of records, inputs and contract bases (ADR-0004), but nothing for these calls. ADR-0035 kept command chaining in C# and pointed at this change to make those handlers shorter and type-checked.

## What Changes

- **Typed data calls.** For every target named in a supplied contract's `data:` list, the generator emits one extension method on `IHandlerData`, in the target feature's namespace (`Karu.Generated.<Feature>`), in a static class `<Feature>Data`:
  ```csharp
  using Karu.Generated.Catalogue;
  using Karu.Generated.Sales;

  foreach (var stock in context.Data.StockByProduct(productId))          // IReadOnlyList<Stock>
      if (stock.OnHand - stock.Reserved < quantity) ...
  context.Data.ReserveStock(stock.Id!.Value, new() { Quantity = quantity });
  var id = context.Data.CreateReservation(new() { Order = orderId, Stock = stock.Id!.Value, Quantity = quantity });
  ```
  - A query (`queries:`) takes its declared `params` as typed parameters (required ones first, optional ones as `= null`) and returns every row as the `from` entity's typed view, read page by page as `Commerce.All` does today.
  - A custom command (`commands:`) takes the record id and a generated `<Command>Args`.
  - A root entity (`creates:`) is `Create<Entity>(<Entity>Values)` and returns the new id.
- **Generated write classes.** `<Command>Args` and `<Entity>Values` are sealed classes with `init` properties typed like the entity views (enums, named types, `long` for references, `<ValueObject>Value` for value fields, `IReadOnlyList<<Child>Values>` for child collections). A field the caller must supply is a C# `required` member; fields with a default, platform-managed fields that trusted code may supply (the owner field, snapshots) and optional fields are nullable and left out when null. Computed fields are not there.
- **Unchanged.** The YAML, the `data:` lists and their run-time check, the string calls, `FakeHandlerData` and the test helpers, typed and untyped handler bases, and the wire format. The generated methods call the existing `Query`, `Create` and `Run`.
- **SDK.** `IHandlerData` gains a `QueryAll` extension (every page of a query), which the generated query methods use and helpers may call.
- **Generator diagnostics.** A target in another feature whose file is not supplied is KARUG002 on the `data:` entry; a generated name that collides (for example a custom command `CreateOrder` next to a created entity `Order`) is KARUG003.
- **Sample** (`../samples/ecommerce`):
  - Every string data call in `Commerce.cs` becomes a typed call; `Commerce.All`, `Commerce.One` and `Commerce.Values` go away where nothing else uses them, and rows are read through typed views.
  - The `ById` query parameters typed `int` (`CartById.cartId`, `Catalogue.ProductById.productId`, `Catalogue.CategoryById.categoryId`, `Customers.CustomerById.customerId`) become `ref:` to their entity, so they take a record id (`long`) without a cast. This changes no SQL and no behaviour. (Not done: the loader refuses a `ref` parameter compared with `id`; see design D9.)
  - The shared handler classes (`BalanceHandler`, `ReservationHandler`, `RefundHandler`) and shared helpers (`Orders.Reserve`, `Orders.Release`, `TaxRules.For`) keep their shape.
  - `samples/backoffice` stays unchanged; generator fixtures under `tests/` cover the cases.

### Behaviour changes (sample)

None. Scenarios, HTTP tests and UI tests pass unchanged.

### Line counts (sample, measured after group 5)

| | Before | After |
| --- | --- | --- |
| Feature YAML (`features/*/*.app.yaml`) | 605 | 605 |
| of which `sales.app.yaml` | 390 | 390 |
| C# (`Commerce.cs`) | 455 | 450 |
| String `Run`/`Create` calls, string queries, `Commerce.Values` dictionaries for handler data | 16, 11, 15 | 0, 0, 0 |
| String-keyed `Get<T>`/`Ref` reads | 52 | 34 |

The five `Commerce.Values` dictionaries left are not handler data: the two `SetChildren` item builders of `Orders.Changes` (typed handler changes are a non-goal), the `InitializeStock` subscriber write and the two `Payments` port calls. The remaining string reads are on handler records and cart or order lines (`record.Children(...)`), which this change does not type. The four `ById` parameters stayed `int` (design D9), so the YAML did not change.

This change is about compile-time safety more than size: the drop in C# lines is expected to be small, and the YAML does not change (the four parameter types stayed `int`, design D9). The plan's target of about 250 lines for `Commerce.cs` is not reached by this change; pricing, tax, stock balances, reservations and the payment adapter stay in C# by design (ADR-0035, ADR-0037).

## Decisions relied on

- ADR-0038 (new): typed handler data, generated for declared targets; the lists stay the run-time boundary. Amends the ADR-0004 follow-up (design plan D4), which ruled out write builders.
- ADR-0004: typed views from a source generator, never committed.
- ADR-0035: chaining stays in C# handlers, made cheaper by this change.
- ADR-0015: references by name, qualified across features; the generated method lives in the target's feature.
- ADR-0030: named types, which the generated classes use as the views do.
- ADR-0031 and ADR-0034: platform fields trusted code may supply on create (owner, snapshots).

## Models touched

- Application model: none (no keyword added; the sample YAML is unchanged).
- UI model: none.
- Infrastructure model: none.
