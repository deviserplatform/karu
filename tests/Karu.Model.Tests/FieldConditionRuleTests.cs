using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>One expected diagnostic: file, line, column, code, exact message and severity.</summary>
sealed record Want(string File, int Line, int Col, string Code, string Message, Severity Severity = Severity.Error);

static class Diag
{
    /// <summary>The fixture reports exactly these diagnostics (in position order), each with its exact message.</summary>
    public static void Exact(string fixture, params Want[] want) => Exact(ModelLoader.Load(ExtFixture.Dir(fixture)).Diagnostics, want);

    public static void Exact(IEnumerable<Diagnostic> found, params Want[] want)
    {
        var actual = found.OrderBy(d => d.File, StringComparer.Ordinal).ThenBy(d => d.Line).ThenBy(d => d.Col).ToList();
        Assert.Equal(want.Length, actual.Count);
        for (var i = 0; i < want.Length; i++)
            ExtFixture.Is(actual[i], want[i].File, want[i].Line, want[i].Col, want[i].Code, want[i].Message, want[i].Severity);
    }

    /// <summary>A copy of a fixture folder with one feature file's text edited; deleted on dispose.</summary>
    public sealed class Scratch : IDisposable
    {
        readonly string _dir = Path.Combine(Path.GetTempPath(), "karu-g4-" + Guid.NewGuid().ToString("N"));
        public Scratch(string fixture, string feature, Func<string, string> edit)
        {
            Copy(ExtFixture.Dir(fixture), _dir);
            var file = Path.Combine(_dir, "features", feature, feature + ".app.yaml");
            File.WriteAllText(file, edit(File.ReadAllText(file)));
        }
        public List<Diagnostic> Load() => ModelLoader.Load(_dir).Diagnostics;
        public BuildResult Build() => MetamodelBuilder.Build(_dir);
        public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }
        static void Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
            foreach (var d in Directory.GetDirectories(from)) Copy(d, Path.Combine(to, Path.GetFileName(d)));
        }
    }
}

/// <summary>Task 4.1: requiredWhen and field readonlyWhen at load (design D4). Each fc-* fixture is the
/// field-conditions-valid model with one change; its expected.txt (ModelLoaderTests) pins the full set.</summary>
public class FieldConditionRuleTests
{
    const string Customers = "features/customers/customers.app.yaml";
    const string Catalogue = "features/catalogue/catalogue.app.yaml";

    [Fact]
    public void Valid_field_conditions_load_with_no_diagnostics() => Assert.Empty(ModelLoader.Load(ExtFixture.Dir("field-conditions-valid")).Diagnostics);

    [Fact]
    public void Path_through_a_reference_is_KARU324_at_the_path() =>
        Diag.Exact("fc-path-through-reference", new Want(Catalogue, 11, 60, Codes.RequiredWhenPath,
            "requiredWhen may use only Product's own fields; 'brand.name' goes through the reference 'brand'."));

    [Fact]
    public void Misspelt_path_is_KARU320_with_did_you_mean() =>
        Diag.Exact("fc-misspelt-path", new Want(Customers, 6, 59, Codes.QueryPathUnresolved,
            "field 'taxNumber' of entity 'Customer' requiredWhen uses 'segmnet', but entity 'Customer' has no field 'segmnet'; did you mean 'segment'?"));

    [Fact]
    public void Value_of_the_wrong_type_is_reported_at_the_value_with_the_enum_values() =>
        Diag.Exact("fc-wrong-value-type", new Want(Catalogue, 10, 105, Codes.ConditionValue,
            "field 'price' of entity 'Product' readonlyWhen compares 'status' with 'Live', which is not one of its values: Draft, Active, Discontinued"));

    [Fact]
    public void Field_conditions_on_a_command_input_are_KARU319_at_the_keyword() =>
        Diag.Exact("fc-command-input",
            new Want(Customers, 13, 41, Codes.FieldConditionMisuse, "requiredWhen applies to entity fields only; 'reason' is an input of command RenameCustomer."),
            new Want(Customers, 14, 41, Codes.FieldConditionMisuse, "readonlyWhen applies to entity fields only; 'label' is an input of command RenameCustomer."));

    [Fact]
    public void Both_required_and_requiredWhen_is_KARU319_at_requiredWhen() =>
        Diag.Exact("fc-required-and-when", new Want(Customers, 6, 59, Codes.FieldConditionMisuse,
            "'taxNumber' is already required; remove required or requiredWhen."));

    [Fact]
    public void ReadonlyWhen_on_a_state_field_is_KARU319_at_readonlyWhen() =>
        Diag.Exact("fc-state-field", new Want(Customers, 8, 73, Codes.FieldConditionMisuse,
            "'status' is a state field and changes only through commands; it cannot declare readonlyWhen."));

    [Fact]
    public void Field_conditions_on_a_child_entity_field_are_KARU319() =>
        Diag.Exact("fc-child-entity",
            new Want(Customers, 12, 43, Codes.FieldConditionMisuse, "CustomerAddress is a child entity; its fields cannot declare requiredWhen yet."),
            new Want(Customers, 13, 32, Codes.FieldConditionMisuse, "CustomerAddress is a child entity; its fields cannot declare readonlyWhen yet."));

    [Fact]
    public void Field_conditions_on_a_computed_field_are_KARU319_and_not_also_KARU903() =>
        Diag.Exact("fc-computed-field",
            new Want(Catalogue, 11, 51, Codes.FieldConditionMisuse, "'premium' is computed and cannot declare requiredWhen."),
            new Want(Catalogue, 12, 56, Codes.FieldConditionMisuse, "'label' is computed and cannot declare readonlyWhen."));

    [Fact]
    public void KARU324_comes_first_so_a_bad_value_on_the_same_path_adds_nothing()
    {
        using var s = new Diag.Scratch("field-conditions-valid", "catalogue",
            t => t.Replace("      note:", "      warrantyMonths: { type: int, requiredWhen: { all: [{ brand.name: 5 }, { field: brand.name, op: eq, value: x }] } }\n      note:"));
        var d = s.Load();
        Assert.Equal(2, d.Count);
        Assert.All(d, x => Assert.Equal(Codes.RequiredWhenPath, x.Code));
    }

    [Fact]
    public void Conditions_take_no_parameters()
    {
        using var s = new Diag.Scratch("field-conditions-valid", "customers",
            t => t.Replace("requiredWhen: { segment: Business } }\n      vatId", "requiredWhen: { segment: { param: s } } }\n      vatId"));
        var d = Assert.Single(s.Load());
        Assert.Equal(Codes.QueryParamNotSupported, d.Code);
        Assert.Contains("conditions take no parameters", d.Message);
    }

    [Fact]
    public void Value_parts_are_own_fields_and_readonlyWhen_may_go_through_a_reference()
    {
        using var s = new Diag.Scratch("customers-valid", "customers", t => t.Replace(
            "      blockReason: { type: string, max: 200 }\n",
            "      blockReason: { type: string, max: 200, requiredWhen: { all: [{ billing.city: Berlin }, { not: { field: billing.country, op: isNull } }] } }\n" +
            "      note:        { type: string, max: 200, readonlyWhen: { status: Blocked } }\n"));
        var build = s.Build();
        Assert.Empty(build.Diagnostics);
        var reason = build.Model!.FindEntity("Customers.Customer")!.Field("blockReason")!;
        var all = Assert.IsType<CondAll>(reason.RequiredWhen);
        Assert.Equal(new CondCompare("billing.city", CondOp.Eq, "Berlin"), all.Items[0]);
        Assert.IsType<CondNot>(all.Items[1]);
    }

    [Fact]
    public void Unknown_path_in_a_nested_requiredWhen_is_KARU320_not_KARU324()
    {
        using var s = new Diag.Scratch("field-conditions-valid", "catalogue",
            t => t.Replace("      note:", "      warrantyMonths: { type: int, requiredWhen: { brnad.name: Lumina } }\n      note:"));
        var d = Assert.Single(s.Load());
        Assert.Equal(Codes.QueryPathUnresolved, d.Code);
        Assert.Contains("did you mean 'brand'?", d.Message);
    }
}
