using Karu.Extensions.Sdk;

namespace HandlersMismatch.Extensions;

/// <summary>No contract attribute (KARU920).</summary>
public sealed class PriceHelper : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input) => HandlerResult.Ok;
}
