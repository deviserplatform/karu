using Karu.Extensions.Sdk;

namespace Handlers.Extensions;

// Deliberate failures: the invoker turns each into a failure (design D6).

/// <summary>Changes a field Product does not have.</summary>
[KaruContract("Catalogue.SetsPrise")]
public sealed class SetsPrise : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input) => HandlerResult.Ok.Set("prise", 1m);
}

/// <summary>Changes the record id.</summary>
[KaruContract("Catalogue.SetsId")]
public sealed class SetsId : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input) => HandlerResult.Ok.Set("id", 9L);
}

/// <summary>Changes a computed field.</summary>
[KaruContract("Catalogue.SetsPremium")]
public sealed class SetsPremium : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input) => HandlerResult.Ok.Set("premium", true);
}

/// <summary>Sets a decimal field to a string.</summary>
[KaruContract("Catalogue.SetsPriceText")]
public sealed class SetsPriceText : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input) => HandlerResult.Ok.Set("price", "cheap");
}

/// <summary>Refuses with an error on a field Product does not have.</summary>
[KaruContract("Catalogue.FailsOnPrise")]
public sealed class FailsOnPrise : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input) => HandlerResult.Fail("prise", "No.");
}

/// <summary>Throws.</summary>
[KaruContract("Catalogue.ThrowsInHandle")]
public sealed class ThrowsInHandle : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input) => throw new InvalidOperationException("boom");
}
