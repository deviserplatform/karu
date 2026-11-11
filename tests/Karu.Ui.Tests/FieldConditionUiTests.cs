using System.Text.Json.Nodes;
using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Ui;

namespace Karu.Ui.Tests;

/// <summary>
/// add-conditions-audit-row-filter task 6 (ui-metadata delta, design D12) on a code-built Customer-like model:
/// <c>requiredWhen</c> is served in its explicit form in the slot of <c>required</c>; <c>readonlyWhen</c> adds nothing.
/// </summary>
public class FieldConditionUiTests
{
    private const string C = Pilot.C;

    private static CondCompare Eq(string path, string v) => new(path, CondOp.Eq, v);

    private static FieldDef F(string name, FieldType t, ConditionDef? requiredWhen = null, ConditionDef? readonlyWhen = null,
        bool req = false, decimal? max = null, string[]? values = null) =>
        Pilot.F(C, "Customer", name, t, req: req, max: max, values: values) with
        {
            RequiredWhen = requiredWhen,
            ReadonlyWhen = readonlyWhen,
        };

    private static AppModel Model(bool conditions = true)
    {
        string[] segments = ["Consumer", "Business"];
        var customer = new EntityDef(C, "Customer",
        [
            F("name", FieldType.String, req: true, max: 100),
            F("segment", FieldType.Enum, req: true, values: segments),
            F("taxNumber", FieldType.String, conditions ? Eq("segment", "Business") : null, max: 30),
            F("region", FieldType.String,
                conditions ? new CondAll([Eq("segment", "Business"), new CondNot(new CondCompare("name", CondOp.IsNull, null))]) : null),
            F("channel", FieldType.String,
                conditions ? new CondCompare("segment", CondOp.In, new object[] { "Business", "Consumer" }) : null),
            F("note", FieldType.String, conditions ? new CondNot(Eq("segment", "Consumer")) : null),
            F("price", FieldType.String, readonlyWhen: conditions ? Eq("segment", "Consumer") : null, max: 10),
        ]);
        var all = new QueryDef("AllCustomers", C, "Catalogue.Customer", ["name", "segment"], null, [new OrderDef("name")]);
        var feature = new FeatureDef(C, "Catalogue", [customer], [all]);
        return new AppModel("backoffice", "Backoffice", [feature], new DataSourceDef("main", "sqlite", "backoffice.db"));
    }

    private static UiMetadata Metadata(bool conditions = true) => EffectiveUi.Compute(Model(conditions), new UiOverrides([]));

    private static JsonObject Field(string page, string field, bool conditions = true) =>
        Pilot.JsonPage(Metadata(conditions), page)["fields"]!.AsArray().Single(f => (string?)f!["field"] == field)!.AsObject();

    [Fact]
    public void Eq_condition_on_create_and_detail_pages_in_required_slot()
    {
        foreach (var page in new[] { "CustomerCreate", "CustomerDetail" })
        {
            var f = Field(page, "taxNumber");
            Assert.Equal("""{"field":"segment","op":"eq","value":"Business"}""", f["requiredWhen"]!.ToJsonString());
            Assert.False(f.ContainsKey("required"));
            // Key order: requiredWhen takes the slot of required, before min/max.
            var keys = f.Select(p => p.Key).ToList();
            Assert.True(keys.IndexOf("requiredWhen") < keys.IndexOf("maxLength"));
            Assert.Equal(["field", "label", "type", "requiredWhen", "maxLength"], keys);
        }
    }

    [Fact]
    public void Serialized_field_json_is_pinned()
    {
        var f = Field("CustomerCreate", "taxNumber");
        Assert.Equal(
            """{"field":"taxNumber","label":{"key":"catalogue.Customer.taxNumber","text":"Tax number"},"type":"string","requiredWhen":{"field":"segment","op":"eq","value":"Business"},"maxLength":30}""",
            f.ToJsonString());
        Assert.Equal(f.ToJsonString(), Field("CustomerDetail", "taxNumber").ToJsonString());
    }

    [Fact]
    public void In_not_and_all_conditions_use_the_explicit_form()
    {
        foreach (var page in new[] { "CustomerCreate", "CustomerDetail" })
        {
            Assert.Equal("""{"field":"segment","op":"in","value":["Business","Consumer"]}""", Field(page, "channel")["requiredWhen"]!.ToJsonString());
            Assert.Equal("""{"not":{"field":"segment","op":"eq","value":"Consumer"}}""", Field(page, "note")["requiredWhen"]!.ToJsonString());
            Assert.Equal("""{"all":[{"field":"segment","op":"eq","value":"Business"},{"not":{"field":"name","op":"isNull"}}]}""",
                Field(page, "region")["requiredWhen"]!.ToJsonString());
            foreach (var name in new[] { "channel", "note", "region" })
                Assert.False(Field(page, name).ContainsKey("required"));
        }
    }

    [Fact]
    public void Static_required_is_unchanged_and_other_fields_have_no_requiredWhen()
    {
        var name = Field("CustomerCreate", "name");
        Assert.True((bool?)name["required"]);
        Assert.False(name.ContainsKey("requiredWhen"));
    }

    [Fact]
    public void Field_with_only_readonlyWhen_has_the_keys_it_has_without_it()
    {
        foreach (var page in new[] { "CustomerCreate", "CustomerDetail" })
        {
            var with = Field(page, "price");
            var without = Field(page, "price", conditions: false);
            Assert.Equal(without.ToJsonString(), with.ToJsonString());
            Assert.False(with.ContainsKey("requiredWhen"));
            Assert.False(with.ContainsKey("readOnly") && page == "CustomerCreate");
        }
    }

    [Fact]
    public void Model_without_field_conditions_has_no_requiredWhen_anywhere()
    {
        Assert.DoesNotContain("requiredWhen", Metadata(conditions: false).ToJson());
    }
}
