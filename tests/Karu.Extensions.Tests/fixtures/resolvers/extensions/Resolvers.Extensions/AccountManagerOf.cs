using Karu.Extensions.Sdk;

namespace Resolvers.Extensions;

[KaruContract("Catalogue.AccountManagerOf")]
public abstract class AccountManagerOfBase : ApproverResolver;

public sealed class AccountManagerOf : AccountManagerOfBase
{
    public override IReadOnlyList<string> Resolve(EntityRecord record) =>
        record.Get<string>("title") == "finance" ? ["dev:finance.dev"] : ["dev:manager.dev"];
}
