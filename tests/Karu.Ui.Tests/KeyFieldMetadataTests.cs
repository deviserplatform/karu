using System.Text.Json;
using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Ui;

namespace Karu.Ui.Tests;

/// <summary>Task 14.3 (design D14, record-keys): an assigned record key is the first form field with <c>key: true</c>, a
/// string key with its <c>maxLength</c> and an integer key with <c>min: 1</c>; a generated key has no form field. Models
/// are built in code.</summary>
public class KeyFieldMetadataTests
{
    private const string S = "sales";

    private static FieldDef Name(string entity) =>
        new("name", FieldType.String, "name", Label.ForField(S, entity, "name"), required: true, max: 100);

    private static KeyDef Declared(KeyType type, bool assigned, int? max) =>
        new([FieldDef.ForDeclaredId(type, assigned, max)], KeySource.Declared, type, assigned,
            assigned ? KeyGeneration.None : type == KeyType.Uuid ? KeyGeneration.Default : KeyGeneration.Identity, max);

    private static AppModel Model()
    {
        var shipper = new EntityDef(S, "Shipper", [Name("Shipper")], key: Declared(KeyType.Uuid, false, null));
        var territory = new EntityDef(S, "Territory",
        [
            Name("Territory"),
            new FieldDef("shipper", FieldType.Ref, "shipper_id", Label.ForField(S, "Territory", "shipper"),
                target: new ReferenceTarget("Sales.Shipper", Naming.Table(S, "Shipper"), KeyType: KeyType.Uuid)),
        ], key: Declared(KeyType.String, true, 20));
        var region = new EntityDef(S, "Region", [Name("Region")], key: Declared(KeyType.Int, true, null));
        var plain = new EntityDef(S, "Plain", [Name("Plain")]);
        return new AppModel("app", "App", [new FeatureDef(S, "Sales", [shipper, territory, region, plain])],
            new DataSourceDef("main", "sqlite", "app.db"));
    }

    private static UiPage Page(UiMetadata m, string name) => m.Pages.Single(p => p.Name == name);

    private static string Json(object? value) => JsonSerializer.Serialize(value, UiMetadata.JsonOptions);

    [Fact]
    public void An_assigned_string_key_is_the_first_form_field()
    {
        var m = DefaultUi.Compute(Model());
        foreach (var page in new[] { "TerritoryCreate", "TerritoryDetail" })
        {
            var fields = Page(m, page).Fields!;
            Assert.Equal(["id", "name", "shipper"], fields.Select(f => f.Field));
            var id = fields[0];
            Assert.Equal(("string", true, 20, true), (id.Type, id.Required, id.MaxLength, id.Key));
            Assert.Null(id.Min);
            Assert.Equal(
                """{"field":"id","label":{"key":"id","text":"Id"},"type":"string","required":true,"maxLength":20,"key":true}""", Json(id));
            Assert.Equal(["id", "name", "shipper"], Page(m, page).Sections!.SelectMany(s => s.Fields));
        }
    }

    [Fact]
    public void An_assigned_integer_key_has_a_minimum_of_one()
    {
        var m = DefaultUi.Compute(Model());
        foreach (var page in new[] { "RegionCreate", "RegionDetail" })
        {
            var fields = Page(m, page).Fields!;
            Assert.Equal(["id", "name"], fields.Select(f => f.Field));
            Assert.Equal(("int", true, 1L, true), (fields[0].Type, fields[0].Required, fields[0].Min, fields[0].Key));
            Assert.Null(fields[0].MaxLength);
            Assert.Equal("""{"field":"id","label":{"key":"id","text":"Id"},"type":"int","required":true,"min":1,"key":true}""", Json(fields[0]));
        }
    }

    [Fact]
    public void A_generated_key_has_no_form_field_and_nothing_carries_key()
    {
        var m = DefaultUi.Compute(Model());
        foreach (var page in new[] { "ShipperCreate", "ShipperDetail", "PlainCreate", "PlainDetail" })
        {
            Assert.Equal(["name"], Page(m, page).Fields!.Select(f => f.Field));
            Assert.All(Page(m, page).Fields!, f => Assert.Null(f.Key));
            Assert.DoesNotContain("\"key\":true", Json(Page(m, page).Fields));
        }
        // Only the two assigned keys, and only on forms: the list columns, with their ids, have no key flag.
        Assert.Equal(["Region", "Territory"], m.Pages.Where(p => p.Fields is not null && p.Fields.Any(f => f.Key == true))
            .Select(p => p.Entity!.Split('/')[1]).Distinct().Order());
        Assert.All(m.Pages.Where(p => p.Columns is not null), p => Assert.All(p.Columns!, c => Assert.Null(c.Key)));
        Assert.DoesNotContain(Page(m, "TerritoryList").Columns!, c => c.Field == "id");
    }

    [Fact]
    public void A_declared_detail_page_still_starts_with_the_assigned_key()
    {
        var form = new FormDef("Sales.Territory", [new SectionDef("Where", ["shipper"]), new SectionDef("Label", ["name"])]);
        var ui = new UiOverrides([new FeatureUi(S, [new PageDef("TerritoryDetail", S, PageTemplate.Detail, null, form)], null)]);
        var m = EffectiveUi.Compute(Model(), ui);
        var detail = Page(m, "TerritoryDetail");
        Assert.Equal(["id", "shipper", "name"], detail.Fields!.Select(f => f.Field));
        Assert.Equal("Where", detail.Sections![0].Title!.Text);
        Assert.Equal(["id", "shipper"], detail.Sections[0].Fields);
        Assert.Equal(["name"], detail.Sections[1].Fields);
        Assert.Equal(true, detail.Fields![0].Key);

        // A section that names the key keeps it where the section puts it.
        var named = new FormDef("Sales.Territory", [new SectionDef("Label", ["name", "id"]), new SectionDef("Where", ["shipper"])]);
        var again = EffectiveUi.Compute(Model(), new UiOverrides([new FeatureUi(S, [new PageDef("TerritoryDetail", S, PageTemplate.Detail, null, named)], null)]));
        Assert.Equal(["name", "id", "shipper"], Page(again, "TerritoryDetail").Fields!.Select(f => f.Field));
    }

    [Fact]
    public void A_reference_to_a_uuid_entity_is_an_ordinary_lookup_field()
    {
        var shipper = Page(DefaultUi.Compute(Model()), "TerritoryCreate").Fields!.Single(f => f.Field == "shipper");
        Assert.Equal(("ref", "/api/lookup/sales/Shipper", (bool?)null), (shipper.Type, shipper.Lookup, shipper.Key));
    }

    [Fact]
    public void The_key_flag_is_left_out_of_the_json_when_it_is_null()
    {
        var json = DefaultUi.Compute(Model()).ToJson();
        // The create and the detail page of each of the two entities with an assigned key.
        Assert.Equal(4, System.Text.RegularExpressions.Regex.Matches(json, "\"key\":true").Count);
        var plain = DefaultUi.Compute(new AppModel("app", "App",
            [new FeatureDef(S, "Sales", [new EntityDef(S, "Plain", [Name("Plain")])])], new DataSourceDef("main", "sqlite", "app.db"))).ToJson();
        Assert.DoesNotContain("\"key\":true", plain);
        Assert.DoesNotContain("\"key\":false", plain);
    }
}
