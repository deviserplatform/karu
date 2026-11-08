using Karu.Extensions.Sdk;

namespace ResolversMismatch.Extensions;

[KaruContract("Catalogue.AccountManagerOf")]
public sealed class BSecondResolver : ApproverResolver
{
    public override IReadOnlyList<string> Resolve(EntityRecord record) => [];
}
