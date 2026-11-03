using Karu.Extensions.Sdk;

namespace Runtime.Handlers;

/// <summary>Always throws, so its command answers 500 extensionFailed.</summary>
[KaruContract("Catalogue.ThrowsInHandle")]
public sealed class ThrowsInHandle : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input) =>
        throw new InvalidOperationException("handler boom");
}
