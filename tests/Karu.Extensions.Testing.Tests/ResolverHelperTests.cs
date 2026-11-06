using Karu.Extensions.Sdk;
using Karu.Generated.Catalogue;

namespace Karu.Extensions.Testing.Tests;

public sealed class TypedPicker : TypedPickApproverResolver
{
    public override IReadOnlyList<string> Resolve(Product record) => record.Price > 1000m ? ["dev:Manager", "dev:manager", "dev:Manager"] : [];
}
[KaruContract("Catalogue.UntypedPick")]
public sealed class UntypedPicker : ApproverResolver
{
    public override IReadOnlyList<string> Resolve(EntityRecord record) => record.Get<decimal?>("price") > 1000m ? ["dev:Manager", "dev:manager", "dev:Manager"] : [];
}
[KaruContract("Catalogue.BrokenPick")]
public sealed class BrokenPicker : ApproverResolver
{
    public override IReadOnlyList<string> Resolve(EntityRecord record) => throw new InvalidOperationException("resolver boom");
}
[KaruContract("Catalogue.BlankPick")]
public sealed class BlankPicker : ApproverResolver
{
    public override IReadOnlyList<string> Resolve(EntityRecord record) => [" "];
}
[KaruContract("Catalogue.EmptyPick")]
public sealed class EmptyPicker : ApproverResolver
{
    public override IReadOnlyList<string> Resolve(EntityRecord record) => [];
}

public sealed class ResolverHelperTests
{
    static ExtensionTestHost Host()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Karu.slnx"))) root = root.Parent;
        return ExtensionTestHost.Load(Path.Combine(root!.FullName, "tests/Karu.Extensions.Testing.Tests/fixtures/resolvers"), typeof(TypedPicker).Assembly);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(1500)]
    public void Typed_and_untyped_helpers_preserve_wire_order_duplicates_case_and_empty_list(int price)
    {
        var host = Host();
        var record = host.Record("Catalogue.Product", new() { ["price"] = (decimal)price });
        var typed = host.Resolve("Catalogue.TypedPick", record);
        Assert.Equal(host.Resolve("Catalogue.UntypedPick", record), typed);
        Assert.Equal(new TypedPicker().Resolve(record), typed);
        Assert.Equal(typed, InvocationResult.FromJson(InvocationResult.ForApprovers("Catalogue.TypedPick", typed).ToJson()).Approvers);
        Assert.Equal(price > 1000 ? new[] { "dev:Manager", "dev:manager", "dev:Manager" } : [], typed);
        Assert.Empty(host.Resolve("Catalogue.EmptyPick", record));
    }

    [Theory]
    [InlineData("BrokenPick", "resolver boom")]
    [InlineData("BlankPick", "Catalogue.BlankPick")]
    public void Helper_reports_qualified_invocation_failure(string contract, string message)
    {
        var host = Host();
        Assert.Contains(message, Assert.Throws<ExtensionTestException>(() => host.Resolve("Catalogue." + contract, host.Record("Catalogue.Product", new()))).Message);
    }

    [Fact]
    public void Wrong_helper_kind_reports_Resolve_not_out_of_range_exception()
    {
        var host = Host();
        Assert.Contains("use Resolve, not Check", Assert.Throws<ExtensionTestException>(() => host.Check("Catalogue.TypedPick", host.Record("Catalogue.Product", new()))).Message);
    }

    [Fact]
    public void Helper_rejects_unknown_contract_wrong_entity_and_null_record()
    {
        var host = Host();
        var record = host.Record("Catalogue.Product", new());
        Assert.Contains("no contract", Assert.Throws<ExtensionTestException>(() => host.Resolve("Catalogue.Unknown", record)).Message);
        var wrong = EntityRecord.Create(new EntitySchema("Catalogue.Other", []), new Dictionary<string, object?>());
        Assert.Contains("Catalogue.Other", Assert.Throws<ExtensionTestException>(() => host.Resolve("Catalogue.TypedPick", wrong)).Message);
        Assert.Throws<ArgumentNullException>(() => host.Resolve("Catalogue.TypedPick", null!));
    }
}
