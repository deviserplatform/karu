using Karu.Extensions.Sdk;

namespace PortsNeither.Extensions;

/// <summary>Overrides neither Handle form (KARU920).</summary>
[KaruContract("Customers.LonelyHandler")]
public sealed class LonelyHandler : CommandHandler
{
    public string Note() => "overrides neither Handle form";
}
