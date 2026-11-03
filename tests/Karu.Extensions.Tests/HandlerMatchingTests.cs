using Karu.Extensions.Sdk;
using Karu.Model.Diagnostics;

namespace Karu.Extensions.Tests;

/// <summary>Matching of command handlers and event subscribers (add-handlers-and-events design D4, D6) on the fixtures
/// <c>handlers</c> (every contract implemented) and <c>handlers-mismatch</c> (wrong kinds, unusable classes, a missing
/// implementation).</summary>
public sealed class HandlerMatchingTests
{
    public static string Handlers => Path.Combine(Fixture.Root, "handlers");
    public static string HandlersMismatch => Path.Combine(Fixture.Root, "handlers-mismatch");

    static string Source(string cls) =>
        Path.Combine(HandlersMismatch, "extensions", "HandlersMismatch.Extensions", cls + ".cs");

    [Fact]
    public void HandlersFixtureBindsEveryContract()
    {
        var result = Fixture.Load(Handlers);
        Assert.Empty(result.Diagnostics);
        Assert.NotNull(result.Invoker);
        var (_, model) = Fixture.Build(Handlers);
        var assembly = ExtensionAssemblyLoader.Load(Fixture.DebugDll(Handlers, "Handlers.Extensions"));
        var match = ContractMatcher.Match(model, [assembly]);
        Assert.Empty(match.Problems);
        Assert.Equal(model.Contracts.Select(c => c.QualifiedName).Order(StringComparer.Ordinal),
            match.Bound.Select(b => b.Schema.QualifiedName).Order(StringComparer.Ordinal));
        var kinds = match.Bound.ToDictionary(b => b.Schema.QualifiedName, b => b.Schema.Kind);
        Assert.Equal(ContractKind.Calculation, kinds["Catalogue.IsPremium"]);
        Assert.Equal(ContractKind.CommandHandler, kinds["Catalogue.ApplyPriceChange"]);
        Assert.Equal(ContractKind.EventHandler, kinds["Catalogue.RecordPriceChange"]);
        Assert.IsAssignableFrom<ICommandHandler>(match.Bound.Single(b => b.Schema.QualifiedName == "Catalogue.ApplyPriceChange").Implementation);
        Assert.IsAssignableFrom<IEventSubscriber>(match.Bound.Single(b => b.Schema.QualifiedName == "Catalogue.RecordPriceChange").Implementation);
    }

    [Fact]
    public void AllHandlerMismatchesReportedAtOnce()
    {
        var result = Fixture.Load(HandlersMismatch);
        Assert.Equal(
        [
            (Codes.ContractKind, "extensions/HandlersMismatch.Extensions/ApplyPriceChange.cs",
                "ApplyPriceChange implements contract 'Catalogue.ApplyPriceChange' as an event handler, but the model declares it as a command handler"),
            (Codes.UnusableImplementation, "extensions/HandlersMismatch.Extensions/NotifyBuyer.cs",
                "NotifyBuyer derives from EventSubscriber but has no public parameterless constructor"),
            (Codes.UnusableImplementation, "extensions/HandlersMismatch.Extensions/PriceHelper.cs",
                "PriceHelper derives from CommandHandler but has no [KaruContract] attribute"),
            (Codes.ContractKind, "extensions/HandlersMismatch.Extensions/RecordPriceChange.cs",
                "RecordPriceChange implements contract 'Catalogue.RecordPriceChange' as a command handler, but the model declares it as an event handler"),
            (Codes.ContractNotImplemented, "features/catalogue/catalogue.app.yaml",
                "contract 'Catalogue.RestockProduct' (command handler) has no implementation in HandlersMismatch.Extensions"),
        ], result.Diagnostics.Select(d => (d.Code, d.File, d.Message)));
        Assert.All(result.Diagnostics, d => Assert.Equal(Severity.Error, d.Severity));
        Assert.Null(result.Invoker);
    }

    [Fact]
    public void SubscriberClassForACommandHandler()
    {
        var d = Assert.Single(Fixture.Load(HandlersMismatch).Diagnostics,
            x => x.Code == Codes.ContractKind && x.Message.StartsWith("ApplyPriceChange ", StringComparison.Ordinal));
        Assert.Equal("KARU917", d.Code);
        Assert.Equal("ApplyPriceChange implements contract 'Catalogue.ApplyPriceChange' as an event handler, but the model declares it as a command handler", d.Message);
    }

    [Fact]
    public void CommandHandlerWithoutAttribute()
    {
        var d = Assert.Single(Fixture.Load(HandlersMismatch).Diagnostics, x => x.File.EndsWith("PriceHelper.cs", StringComparison.Ordinal));
        Assert.Equal("KARU920", d.Code);
        Assert.Equal("PriceHelper derives from CommandHandler but has no [KaruContract] attribute", d.Message);
        Assert.Equal((SourceLocationTests.LineOf(Source("PriceHelper"), "Handle("), 1), (d.Line, d.Col));
    }

    [Fact]
    public void NotImplementedNamesTheCommandHandlerKind()
    {
        var d = Assert.Single(Fixture.Load(HandlersMismatch).Diagnostics, x => x.Code == Codes.ContractNotImplemented);
        Assert.Equal("KARU915", d.Code);
        Assert.Contains("(command handler)", d.Message);
        var lines = File.ReadAllLines(Path.Combine(HandlersMismatch, "features", "catalogue", "catalogue.app.yaml"));
        var line = Array.FindIndex(lines, l => l.TrimStart().StartsWith("RestockProduct:", StringComparison.Ordinal)) + 1;
        Assert.Equal((line, 3), (d.Line, d.Col));
    }

    [Fact]
    public void WrongKindLineIsTheHandleMethod()
    {
        var diagnostics = Fixture.Load(HandlersMismatch).Diagnostics.Where(x => x.Code == Codes.ContractKind).ToArray();
        var subscriber = Source("ApplyPriceChange");
        var handler = Source("RecordPriceChange");
        Assert.True(SourceLocationTests.LineOf(subscriber, "Handle(") > 1);
        Assert.Equal(
        [
            ("extensions/HandlersMismatch.Extensions/ApplyPriceChange.cs", SourceLocationTests.LineOf(subscriber, "Handle("), 1),
            ("extensions/HandlersMismatch.Extensions/RecordPriceChange.cs", SourceLocationTests.LineOf(handler, "Handle("), 1),
        ], diagnostics.Select(d => (d.File, d.Line, d.Col)));
        Assert.Equal($"extensions/HandlersMismatch.Extensions/ApplyPriceChange.cs:{SourceLocationTests.LineOf(subscriber, "Handle(")}:1: error KARU917: " +
                     "ApplyPriceChange implements contract 'Catalogue.ApplyPriceChange' as an event handler, but the model declares it as a command handler",
            diagnostics[0].ToString());
    }

    [Fact]
    public void BoundContractChecksTheNewKinds()
    {
        var (_, model) = Fixture.Build(Handlers);
        var handler = SchemaMap.Contract(model.FindContract("Catalogue.ApplyPriceChange")!, model);
        var subscriber = SchemaMap.Contract(model.FindContract("Catalogue.RecordPriceChange")!, model);
        Assert.Equal("Contract 'Catalogue.ApplyPriceChange' is a command handler, but Karu.Extensions.Tests.CreatesPriceChang does not implement ICommandHandler. (Parameter 'Implementation')",
            Assert.Throws<ArgumentException>(() => new BoundContract(handler, new CreatesPriceChang())).Message);
        Assert.Equal("Contract 'Catalogue.RecordPriceChange' is an event handler, but Karu.Extensions.Tests.SetsBrand does not implement IEventSubscriber. (Parameter 'Implementation')",
            Assert.Throws<ArgumentException>(() => new BoundContract(subscriber, new SetsBrand())).Message);
        Assert.Same(handler, new BoundContract(handler, new SetsBrand()).Schema);
    }
}
