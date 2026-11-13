using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Model;
using Karu.Model.Diagnostics;
using Karu.Model.Extensions;

namespace Karu.Extensions.Tests;

/// <summary>Binding the ports of <c>infra/connectors.yaml</c> to the classes of the <c>ports</c> fixture, through the matcher
/// and the loader (add-connector-ports design D7, tasks 5.1 to 5.3). Only KARU931, KARU932 and KARU920/908 are compared, so
/// model rules of other groups do not matter.</summary>
public sealed class PortAdapterMatcherTests : IDisposable
{
    const string Port = "Customers.TaxRegistry";
    const string Project = "Ports.Extensions";
    static string Ports => Path.Combine(Fixture.Root, "ports");
    static string AdaptersFile => Path.Combine(Ports, "extensions", Project, "Adapters.cs").Replace('\\', '/');
    readonly Fixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    static readonly Lazy<AppModel> Model = new(() => Fixture.Build(Ports).Model);
    static readonly Lazy<ExtensionAssembly> Assembly = new(() => ExtensionAssemblyLoader.Load(Fixture.DebugDll(Ports, Project)));

    static ConnectorBindingDef Binding(string adapter, params string[] settings) =>
        new([new PortBindingDef(Port, adapter, settings.Select(k => new SettingRefDef(k, SettingSource.Setting, "X:" + k)).ToArray(), TimeSpan.FromSeconds(5))]);

    static PortMatchResult Match(string adapter, params string[] settings) =>
        PortAdapterMatcher.Match(Model.Value, Binding(adapter, settings), [Assembly.Value]);

    static PortProblem Single(string adapter, params string[] settings)
    {
        var result = Match(adapter, settings);
        Assert.Empty(result.Bound);
        return Assert.Single(result.Problems);
    }

    /// <summary>The line of the first method of a fixture class: the class line + 2 (its brace line, then the method).</summary>
    static int FirstMethodLine(string cls) =>
        Array.FindIndex(File.ReadAllLines(AdaptersFile), l => l.Contains($"class {cls} ")) + 3;

    /// <summary>A temp copy of the fixture whose binding file binds <paramref name="adapter"/> to the port.</summary>
    string Variant(string adapter, string settings = "")
    {
        var copy = _fixture.Copy(Ports);
        File.WriteAllText(Path.Combine(copy, "infra", "connectors.yaml"), $"bindings:\n  {Port}:\n    adapter: {adapter}\n{settings}");
        return copy;
    }

    const string BothSettings = "    settings:\n      baseUrl: { setting: \"TaxRegistry:BaseUrl\" }\n      apiKey: { secret: TAX_REGISTRY_API_KEY }\n";

    static ExtensionLoadResult Load(string folder)
    {
        var loaded = ModelLoader.Load(folder);
        Assert.False(loaded.HasErrors, string.Join("\n", loaded.Diagnostics));
        var built = MetamodelBuilder.Build(loaded);
        return ExtensionLoader.Load(loaded, built.Model!, built.Notifications, built.Connectors);
    }

    static List<string> Relevant(ExtensionLoadResult r) =>
        r.Diagnostics.Where(d => d.Code is Codes.PortAdapter or Codes.AdapterOperation or Codes.UnusableImplementation or Codes.UnusedContract)
            .Select(d => d.ToString()).ToList();

    // --- the good adapter, through the loader ---

    [Fact]
    public void The_fixture_binds_its_adapter_and_exposes_ports_and_contracts()
    {
        var result = Load(Ports);
        Assert.Empty(result.Diagnostics);
        Assert.False(result.HasErrors);
        var bound = Assert.Single(result.Ports);
        Assert.Equal(Port, bound.Key);
        Assert.Equal(Port, bound.Value.Port);
        Assert.Equal("Ports.Extensions.FakeTaxRegistry", bound.Value.Instance.GetType().FullName);
        Assert.Equal(["baseUrl", "apiKey"], bound.Value.Settings);
        Assert.Equal(["Locate", "Probe", "Verify"], bound.Value.Operations.Keys.Order(StringComparer.Ordinal));
        var verify = bound.Value.Operations["Verify"];
        Assert.Equal("Ports.Extensions.TaxNumberQuery", verify.Input.FullName);
        Assert.Equal("Ports.Extensions.TaxNumberCheck", verify.Output.FullName);
        Assert.Equal("Verify", verify.Method.Name);
        Assert.Equal("Customers.CheckTaxNumber", Assert.Single(result.Contracts).Schema.QualifiedName);
        Assert.NotNull(result.Invoker);
    }

    [Fact]
    public void Validate_without_values_needs_no_setting_to_be_set()
    {
        // The settings are only named in the binding; nothing is read at load time.
        var result = Load(Variant("FakeTaxRegistry", BothSettings));
        Assert.Empty(result.Diagnostics);
        Assert.Single(result.Ports);
    }

    [Fact]
    public void Adapter_classes_raise_no_KARU908_and_no_KARU920()
    {
        var result = Load(Ports);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code is Codes.UnusedContract or Codes.UnusableImplementation);
        Assert.Empty(Relevant(result));
    }

    [Fact]
    public void Nullable_value_types_are_accepted()
    {
        var result = Match("NullableRegistry");
        Assert.Empty(result.Problems);
        var ops = result.Bound[Port].Operations;
        Assert.Equal(typeof(DateOnly?), ops["Probe"].Output.GetProperty("Seen")!.PropertyType);
        Assert.Equal(typeof(int?), ops["Probe"].Input.GetProperty("Attempt")!.PropertyType);
    }

    [Fact]
    public void A_model_without_bindings_needs_no_assembly_and_has_no_ports()
    {
        var loaded = ModelLoader.Load(Path.Combine(Fixture.Root, "good"));
        var built = MetamodelBuilder.Build(loaded);
        var result = PortAdapterMatcher.Match(built.Model!, ConnectorBindingDef.Empty, []);
        Assert.Empty(result.Problems);
        Assert.Empty(result.Bound);

        var copy = _fixture.Copy(Path.Combine(Fixture.Root, "good"), withBuild: false);
        var load = Load(copy);
        Assert.Empty(load.Ports);
        Assert.DoesNotContain(load.Diagnostics, d => d.Code is Codes.PortAdapter or Codes.AdapterOperation);
    }

    [Fact]
    public void A_binding_of_an_undeclared_port_is_left_to_the_model_rules()
    {
        var binding = new ConnectorBindingDef([new PortBindingDef("Customers.Missing", "NoSuchClass", [], TimeSpan.FromSeconds(5))]);
        var result = PortAdapterMatcher.Match(Model.Value, binding, [Assembly.Value]);
        Assert.Empty(result.Problems);
        Assert.Empty(result.Bound);
    }

    [Fact]
    public void An_adapter_nobody_names_is_not_a_problem_when_requireAll_is_false()
    {
        var result = PortAdapterMatcher.Match(Model.Value, Binding("Absent"), [], requireAll: false);
        Assert.Empty(result.Problems);
        Assert.Empty(result.Bound);
    }

    // --- 5.1 class matching (KARU931) ---

    [Fact]
    public void Missing_adapter_fails_at_the_adapter_value_with_a_suggestion()
    {
        var result = Load(Variant("FakeTaxRegistri", BothSettings));
        Assert.True(result.HasErrors);
        Assert.Empty(result.Ports);
        Assert.Null(result.Invoker);
        Assert.Equal(
            ["infra/connectors.yaml:3:14: error KARU931: No class 'FakeTaxRegistri' deriving from PortAdapter was found in the extension projects (did you mean 'FakeTaxRegistry'?)."],
            Relevant(result));
    }

    [Fact]
    public void A_name_nobody_resembles_gets_no_suggestion()
    {
        var problem = Single("Zzzzzzzzzzzzzzzz");
        Assert.Equal(PortProblemKind.Missing, problem.Kind);
        Assert.Equal("No class 'Zzzzzzzzzzzzzzzz' deriving from PortAdapter was found in the extension projects.", problem.Message);
    }

    [Fact]
    public void A_class_not_deriving_from_PortAdapter_is_not_a_candidate()
    {
        var result = Load(Variant("NotAnAdapter"));
        Assert.Contains(Relevant(result), l => l.StartsWith("infra/connectors.yaml:3:14: error KARU931: No class 'NotAnAdapter' deriving from PortAdapter was found"));
    }

    [Fact]
    public void Two_classes_with_the_adapters_name_are_ambiguous()
    {
        var result = Load(Variant("TwinRegistry"));
        Assert.Equal(
            ["infra/connectors.yaml:3:14: error KARU931: 'TwinRegistry' is found in Ports.Extensions.One.TwinRegistry and Ports.Extensions.Two.TwinRegistry; rename one."],
            Relevant(result));
    }

    [Theory]
    [InlineData("AbstractRegistry", PortProblemKind.Abstract)]
    [InlineData("HiddenRegistry", PortProblemKind.NotPublic)]
    [InlineData("ArgumentRegistry", PortProblemKind.NoParameterlessConstructor)]
    public void A_class_of_the_wrong_shape_fails_with_the_shape_message(string adapter, PortProblemKind kind)
    {
        var problem = Single(adapter);
        Assert.Equal(kind, problem.Kind);
        Assert.Equal($"{adapter} must be a public, non-abstract class with a public parameterless constructor.", problem.Message);
        Assert.False(problem.IsOperationProblem);

        var diagnostics = Relevant(Load(Variant(adapter)));
        Assert.Equal([$"infra/connectors.yaml:3:14: error KARU931: {adapter} must be a public, non-abstract class with a public parameterless constructor."], diagnostics);
    }

    [Fact]
    public void A_throwing_constructor_fails_with_its_message()
    {
        var problem = Single("ThrowingRegistry");
        Assert.Equal(PortProblemKind.NotCreatable, problem.Kind);
        Assert.Equal("ThrowingRegistry could not be created: no network in the fixture", problem.Message);
    }

    [Fact]
    public void A_setting_the_binding_lacks_fails_at_the_binding_key()
    {
        var result = Load(Variant("NeedsRegionRegistry", BothSettings));
        Assert.Equal(
            ["infra/connectors.yaml:2:3: error KARU931: NeedsRegionRegistry needs the setting 'region'; add it under settings of Customers.TaxRegistry."],
            Relevant(result));

        var problem = Single("NeedsRegionRegistry", "baseUrl");
        Assert.Equal(PortProblemKind.MissingSetting, problem.Kind);
        Assert.Null(problem.Location);
        Assert.Empty(Match("NeedsRegionRegistry", "baseUrl", "region").Problems);
    }

    // --- 5.2 operations (KARU932), each at the class source ---

    [Theory]
    [InlineData("NoLocateRegistry", PortProblemKind.MissingOperation,
        "NoLocateRegistry has no method for operation 'Locate' of Customers.TaxRegistry; add public Task<TOut> Locate(TIn input, PortCallContext context).")]
    [InlineData("TwoVerifyRegistry", PortProblemKind.DuplicateOperation,
        "TwoVerifyRegistry has 2 methods named 'Verify'; keep one.")]
    [InlineData("NoContextRegistry", PortProblemKind.WrongSignature,
        "NoContextRegistry.Verify must take (TIn input, PortCallContext context) and return Task<TOut>.")]
    [InlineData("WrongOutputRegistry", PortProblemKind.OutputMismatch,
        "WrongOutputRegistry.Verify: output field 'valid' is bool, but TaxNumberCheckText.Valid is String.")]
    [InlineData("NoCountryRegistry", PortProblemKind.InputMismatch,
        "NoCountryRegistry.Verify: input field 'country' has no property Country in TaxNumberQueryNoCountry.")]
    [InlineData("ExtraInputRegistry", PortProblemKind.InputMismatch,
        "ExtraInputRegistry.Verify: TaxNumberQueryWithRegion.Region is not an input field; the input fields are taxNumber, country.")]
    [InlineData("ShortAddressRegistry", PortProblemKind.InputMismatch,
        "ShortAddressRegistry.Locate: field 'billTo' is the value object Customers.Address, but ShipToAddress has no property PostalCode.")]
    [InlineData("ExtraOutputRegistry", PortProblemKind.OutputMismatch,
        "ExtraOutputRegistry.Verify: TaxNumberCheckWithScore.Score is not an output field; the output fields are valid.")]
    [InlineData("ExtraPartRegistry", PortProblemKind.InputMismatch,
        "ExtraPartRegistry.Locate: field 'billTo' is the value object Customers.Address, but BillToAddressWithCity.City is not one of its parts; the parts are line1, postalCode.")]
    public void An_operation_problem_is_reported_at_the_class_source(string adapter, PortProblemKind kind, string message)
    {
        var problem = Single(adapter);
        Assert.Equal(kind, problem.Kind);
        Assert.Equal(message, problem.Message);
        Assert.True(problem.IsOperationProblem);
        var at = problem.Location!;
        Assert.Equal(new SourceLocation(AdaptersFile, FirstMethodLine(adapter), 1), at with { File = at.File.Replace('\\', '/') });

        var diagnostic = Assert.Single(Relevant(Load(Variant(adapter))));
        Assert.Equal($"{AdaptersFile}:{FirstMethodLine(adapter)}:1: error KARU932: {message}", diagnostic);
    }

    [Fact]
    public void Operation_problems_do_not_bind_the_port()
    {
        var result = Load(Variant("NoLocateRegistry"));
        Assert.Empty(result.Ports);
        Assert.Empty(result.Contracts);
        Assert.Null(result.Invoker);
    }

    // --- 5.3 KARU920 for a handler overriding neither Handle ---

    [Fact]
    public void A_handler_overriding_neither_Handle_form_is_KARU920_at_its_class()
    {
        var folder = Path.Combine(Fixture.Root, "ports-neither");
        var result = Fixture.Load(folder);
        Assert.True(result.HasErrors);
        Assert.Empty(result.Contracts);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(Codes.UnusableImplementation, diagnostic.Code);
        Assert.EndsWith("extensions/PortsNeither.Extensions/LonelyHandler.cs", diagnostic.File);
        Assert.Equal("LonelyHandler must override Handle(record, input) or Handle(record, input, context).", diagnostic.Message);
    }

    [Fact]
    public void A_handler_overriding_the_context_form_alone_is_usable()
    {
        var result = Load(Ports);
        Assert.Single(result.Contracts);
    }

    [Fact]
    public void The_source_locator_finds_the_context_form_of_Handle()
    {
        var assembly = Assembly.Value;
        using var locator = new SourceLocator(assembly);
        var type = assembly.Types.Single(t => t.Name == "CheckTaxNumber");
        var location = locator.Locate(type);
        var file = Path.Combine(Ports, "extensions", Project, "CheckTaxNumber.cs");
        Assert.Equal(file.Replace('\\', '/'), location.File.Replace('\\', '/'));
        Assert.Equal(Array.FindIndex(File.ReadAllLines(file), l => l.Contains("Handle(EntityRecord record, EntityRecord input, HandlerContext context)")) + 1, location.Line);
    }
}
