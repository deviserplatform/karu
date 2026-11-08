using Karu.Extensions.Sdk;

namespace ResolversMismatch.Extensions;

[KaruContract("Catalogue.NoConstructor")]
public sealed class NoConstructor : ApproverResolver
{
    public NoConstructor(string required) { }
    public override IReadOnlyList<string> Resolve(EntityRecord record) => [];
}
