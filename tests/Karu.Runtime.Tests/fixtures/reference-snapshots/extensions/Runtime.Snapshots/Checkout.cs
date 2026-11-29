using Karu.Extensions.Sdk;

namespace Runtime.Snapshots;

/// <summary>Creates an Order with a line per cart line (a trusted nested write, which the lines' refWhen still checks).</summary>
[KaruContract("Sales.Checkout")]
public sealed class Checkout : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context)
    {
        var lines = record.Children("lines").Select(l => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
        {
            ["product"] = l.Ref("product")!.Id,
            ["quantity"] = l.Get<int>("quantity"),
        }).ToList();
        context.Data.Create("Order", new Dictionary<string, object?> { ["number"] = "O-" + record.Id, ["lines"] = lines });
        return HandlerResult.Ok;
    }
}
