using Karu.Extensions.Sdk;

namespace Runtime.Handlers;

/// <summary>The delete handler: refuses a product whose sku starts with KEEP, accepts the rest.</summary>
[KaruContract("Catalogue.GuardDelete")]
public sealed class GuardDelete : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input) =>
        record.Get<string>("sku").StartsWith("KEEP", StringComparison.Ordinal)
            ? HandlerResult.Fail(null, "Kept products cannot be deleted.")
            : HandlerResult.Ok;
}
