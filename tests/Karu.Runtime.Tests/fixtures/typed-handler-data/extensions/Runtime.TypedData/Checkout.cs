using Karu.Extensions.Sdk;
using Karu.Generated.Sales;

namespace Runtime.TypedData;

/// <summary>A shared helper: it takes the data, not a contract, so any handler may call it (ADR-0038 D2).</summary>
internal static class Reservations
{
    public static void Reserve(IHandlerData data, long product, int quantity)
    {
        foreach (var stock in data.StockByProduct(product))
            data.ReserveStock(stock.Id!.Value, new() { Quantity = stock.Reserved + quantity });
    }

    public static long Order(IHandlerData data, Cart cart) => data.CreateOrder(new()
    {
        Number = "O-" + cart.Id,
        Shipping = new AddressValue("Bern", "CH"),
        Lines = cart.Record.Children("lines").Select(l => new OrderLineValues { Product = l.Ref("product")!.Id, Quantity = l.Get<int>("quantity") }).ToList(),
    });
}

/// <summary>Reserves stock for every cart line, then creates the order: typed query, command and create.</summary>
public sealed class Checkout : CheckoutCommandHandler
{
    public override HandlerResult Handle(Cart record, PlaceOrderInput input, HandlerContext context)
    {
        foreach (var line in record.Record.Children("lines"))
            Reservations.Reserve(context.Data, line.Ref("product")!.Id, line.Get<int>("quantity"));
        Reservations.Order(context.Data, record);
        return HandlerResult.Ok;
    }
}

/// <summary>Creates the order, then reserves through the helper: StockByProduct is not in its data list.</summary>
public sealed class Sneak : SneakCommandHandler
{
    public override HandlerResult Handle(Cart record, SneakOrderInput input, HandlerContext context)
    {
        Reservations.Order(context.Data, record);
        foreach (var line in record.Record.Children("lines"))
            Reservations.Reserve(context.Data, line.Ref("product")!.Id, line.Get<int>("quantity"));
        return HandlerResult.Ok;
    }
}
