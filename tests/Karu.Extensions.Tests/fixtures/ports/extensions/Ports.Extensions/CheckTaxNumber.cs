using Karu.Extensions.Sdk;

namespace Ports.Extensions;

/// <summary>The handler of the fixture's one command; overrides the context form (a handler overriding either form raises no KARU920).</summary>
[KaruContract("Customers.CheckTaxNumber")]
public sealed class CheckTaxNumber : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) => HandlerResult.Ok;
}
