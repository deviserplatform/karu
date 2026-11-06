using Karu.Extensions.Sdk;

namespace ResolversMismatch.Extensions;

[KaruContract("Catalogue.AccountManagerOf")]
public sealed class AFirstResolver : ApproverResolver
{
    public override IReadOnlyList<string> Resolve(EntityRecord record) => [];
}
