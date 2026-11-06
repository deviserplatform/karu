using Karu.Extensions.Sdk;

namespace ResolversMismatch.Extensions;

public sealed class ResolverHelper : ApproverResolver
{
    public override IReadOnlyList<string> Resolve(EntityRecord record) => [];
}
