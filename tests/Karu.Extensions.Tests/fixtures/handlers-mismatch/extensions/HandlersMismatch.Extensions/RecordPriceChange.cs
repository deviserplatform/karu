using Karu.Extensions.Sdk;

namespace HandlersMismatch.Extensions;

/// <summary>A command handler class for an event handler contract (KARU917).</summary>
[KaruContract("Catalogue.RecordPriceChange")]
public sealed class RecordPriceChange : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input) => HandlerResult.Ok;
}
