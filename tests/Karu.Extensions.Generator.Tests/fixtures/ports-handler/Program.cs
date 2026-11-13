using Karu.Extensions.Sdk;
using Karu.Generated.Customers;

var schema = new EntitySchema("Customers.Customer", [new("taxNumber", FieldKind.String)]);
var record = EntityRecord.Create(schema, new Dictionary<string, object?> { ["taxNumber"] = "de 123" });
var input = EntityRecord.Create(new EntitySchema("Customers.VerifyTaxNumber", []), new Dictionary<string, object?>());
var context = new HandlerContext("r-1", name => new Registry(name));
var handler = (ICommandHandler)new Checker();
var result = handler.Handle(record, input, context);
if (result.Changes.Single().Value is not "DE123") return 1;
try { handler.Handle(record, input); return 2; }
catch (InvalidOperationException e) when (e.Message == "Customers.CheckTaxNumber uses ports and runs with a context.") { }
Console.WriteLine("Typed handler with a port ran.");
return 0;

public sealed class Registry(string name) : IPortClient
{
    public string Port => name;
    public PortValues Call(string operation, IReadOnlyDictionary<string, object?> values) => throw new NotSupportedException();
}

public sealed class Checker : CheckTaxNumberCommandHandler
{
    public override HandlerResult Handle(Customer record, VerifyTaxNumberInput input, HandlerContext context)
    {
        var port = context.Port("TaxRegistry");
        return port.Port == "TaxRegistry" ? HandlerResult.Ok.Set(Customer.Fields.TaxNumber, "DE123") : HandlerResult.Ok;
    }
}
