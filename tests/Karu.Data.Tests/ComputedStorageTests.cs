using System.Text.Json;
using Karu.Data.Dialect;
using Karu.Data.Migrations;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.Tests;

/// <summary>add-extension-sdk group 5 (D9): a stored computed field is an ordinary nullable column; one that is not
/// stored has no column, so it is never selected, sorted or filtered, and a body that sets either is <c>readOnly</c>.</summary>
public class ComputedStorageTests
{
    private static FieldDef F(string name, FieldType type, bool required = false, bool unique = false) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", "Product", name), required, unique, precision: 12, scale: 2);

    /// <summary>Product with a stored <c>premium</c> (Catalogue.IsPremium) and a <c>label</c> calculated on read
    /// (Catalogue.ProductLabel), built like MetamodelBuilder does (read-only, not required).</summary>
    internal static readonly EntityDef Product = new("catalogue", "Product",
    [
        new FieldDef("label", FieldType.String, Naming.Column("label"), Label.ForField("catalogue", "Product", "label"),
            readOnly: true, computed: "Catalogue.ProductLabel"),
        F("sku", FieldType.String, required: true, unique: true),
        F("name", FieldType.String, required: true),
        F("price", FieldType.Decimal, required: true),
        new FieldDef("premium", FieldType.Bool, Naming.Column("premium"), Label.ForField("catalogue", "Product", "premium"),
            readOnly: true, computed: "Catalogue.IsPremium", stored: true),
    ]);

    private static readonly AppModel Model = new("backoffice", "Back office",
        [new FeatureDef("catalogue", "Catalogue", [Product],
        [
            new QueryDef("PremiumProducts", "catalogue", "Catalogue.Product", ["sku", "premium"],
                new CondCompare("premium", CondOp.Eq, true), [new OrderDef("premium")]),
            new QueryDef("Bad", "catalogue", "Catalogue.Product", ["sku", "label"], null, []),
        ])
        {
            Contracts =
            [
                new ContractDef("IsPremium", "catalogue", ContractKind.Calculation, "Catalogue.Product", FieldType.Bool, []),
                new ContractDef("ProductLabel", "catalogue", ContractKind.Calculation, "Catalogue.Product", FieldType.String, []),
            ],
        }],
        new DataSourceDef("default", "sqlite", null));

    private sealed class Identity : IValueConverter
    {
        public object? ToDb(FieldDef field, object? value) => value;
        public object? FromDb(FieldDef field, object? stored) => stored;
    }

    private static QueryDef Query(string name) => Model.Features[0].Queries.Single(q => q.Name == name);

    [Fact]
    public void Columns_skip_the_field_that_is_not_stored()
    {
        Assert.Equal(["id", "deletedAt", "sku", "name", "price", "premium"], Product.Columns.Select(f => f.Name));
        Assert.Equal("name", Product.DisplayField.Name);
    }

    // 5.1: the snapshot holds premium as an optional column and no label.

    [Fact]
    public void Snapshot_holds_stored_premium_as_not_required_and_no_label()
    {
        var table = Assert.Single(ModelSnapshot.From([Product]).Tables);
        Assert.Equal(["id", "deletedAt", "sku", "name", "price", "premium"], table.Columns.Select(c => c.Name));
        var premium = table.Columns.Single(c => c.Name == "premium");
        Assert.Equal(("bool", false, false), (premium.FieldType, premium.Required, premium.Unique));

        var json = ModelSnapshot.From([Product]).ToJson();
        Assert.DoesNotContain("label", json);
        Assert.DoesNotContain("computed", json);
        Assert.Contains("\"formatVersion\": 2", json);
        Assert.Equal(json, ModelSnapshot.Parse(json).ToJson());
    }

    [Fact]
    public void Stored_computed_field_has_the_snapshot_of_an_optional_field()
    {
        var plain = new EntityDef("catalogue", "Product",
        [
            F("sku", FieldType.String, required: true, unique: true),
            F("name", FieldType.String, required: true),
            F("price", FieldType.Decimal, required: true),
            F("premium", FieldType.Bool),
        ]);
        Assert.Equal(ModelSnapshot.From([plain]).ToJson(), ModelSnapshot.From([Product]).ToJson());
    }

    [Fact]
    public void New_entity_operations_have_no_label_column_or_index()
    {
        var ops = SchemaOperation.ForNewEntity(Product);
        var create = Assert.IsType<CreateTable>(ops[0]);
        Assert.DoesNotContain(create.Entity.Columns, f => f.Name == "label");
        Assert.Equal(["ux_catalogue_product_sku"], ops.Skip(1).OfType<CreateUniqueIndex>().Select(i => i.IndexName));
    }

    // 5.2: diffing a snapshot of the new model against itself finds nothing; label never becomes a column.

    [Fact]
    public void Alter_diff_ignores_the_field_that_is_not_stored()
    {
        var old = ModelSnapshot.From([Product]);
        var r = AlterDiff.Compare(old.Tables[0], Product, old);
        Assert.Null(r.Alter);
    }

    [Fact]
    public void Alter_diff_adds_stored_premium_as_a_nullable_fill_null_column()
    {
        var before = new EntityDef("catalogue", "Product",
        [
            F("sku", FieldType.String, required: true, unique: true),
            F("name", FieldType.String, required: true),
            F("price", FieldType.Decimal, required: true),
        ]);
        var old = ModelSnapshot.From([before]);
        var r = AlterDiff.Compare(old.Tables[0], Product, old);
        var alter = Assert.IsType<AlterTable>(r.Alter);
        var add = Assert.IsType<AddColumn>(Assert.Single(alter.Columns));
        Assert.Equal("premium", add.Field.Name);
        Assert.IsType<FillNull>(add.Fill);
        Assert.Empty(r.Review);
        Assert.Equal("Catalogue.Product: add premium", alter.Summary);
    }

    // 5.3: resolver and body rules.

    [Fact]
    public void ById_and_List_select_no_label_column()
    {
        var byId = QueryResolver.ById(Model, Product, 7);
        Assert.Equal(["id", "sku", "name", "price", "premium"], byId.Select.Select(s => s.Path));
        var list = QueryResolver.ListQuery(Model, Product, new ListRequest()).Query!;
        Assert.Equal(["id", "sku", "name", "price", "premium"], list.Select.Select(s => s.Path));
        Assert.DoesNotContain(list.Select, s => s.Column == "label");
    }

    [Fact]
    public void Matching_selects_no_label_column_and_filters_on_premium()
    {
        var q = QueryResolver.Matching(Model, Product, [1, 2], new CondCompare("premium", CondOp.Eq, true), new Identity());
        Assert.Equal(["id"], q.Select.Select(s => s.Path));
        var all = Assert.IsType<RAll>(q.Where);
        var rest = Assert.IsType<RAll>(all.Items[1]);
        var premium = Assert.IsType<RCompare>(rest.Items[1]);
        Assert.Equal(("premium", Op.Eq, (object?)true), (premium.Field.Column, premium.Op, premium.Value));
    }

    [Fact]
    public void List_sort_on_label_is_the_existing_unknown_sort_error()
    {
        var r = QueryResolver.ListQuery(Model, Product, new ListRequest(Sort: "label"));
        Assert.Null(r.Query);
        var e = Assert.Single(r.Errors);
        Assert.Equal(("sort", "unknownField", "Product has no field 'label' to sort by."), (e.Parameter, e.Code, e.Message));
    }

    [Fact]
    public void List_sort_on_premium_is_accepted()
    {
        var r = QueryResolver.ListQuery(Model, Product, new ListRequest(Sort: "premium", Dir: "desc"));
        Assert.True(r.IsValid);
        Assert.Collection(r.Query!.OrderBy,
            s => { Assert.Equal("premium", s.Field.Path); Assert.True(s.Descending); },
            s => Assert.Equal("id", s.Field.Path));
    }

    [Fact]
    public void Named_query_filters_and_sorts_on_stored_premium()
    {
        var r = QueryResolver.NamedQuery(Model, Query("PremiumProducts"), new ListRequest(Sort: "premium")
        {
            Filters = ["premium:eq:true"], AllowedFilters = ["premium"],
        }, new Identity());
        Assert.True(r.IsValid);
        Assert.Equal(["id", "sku", "premium"], r.Query!.Select.Select(s => s.Path));
        Assert.Equal("premium", r.Query.OrderBy[0].Field.Path);
    }

    [Fact]
    public void Filter_on_label_is_the_existing_filter_error()
    {
        var notOffered = QueryResolver.NamedQuery(Model, Query("PremiumProducts"),
            new ListRequest { Filters = ["label:eq:x"], AllowedFilters = ["premium"] }, new Identity());
        var e = Assert.Single(notOffered.Errors);
        Assert.Equal(("f", UserFilters.NotAllowedCode), (e.Parameter, e.Code));
        Assert.Null(notOffered.Query);

        // Even an allow-list that names label (KARU907 refuses it in YAML) cannot filter on it.
        var allowed = QueryResolver.NamedQuery(Model, Query("PremiumProducts"),
            new ListRequest { Filters = ["label:eq:x"], AllowedFilters = ["label"] }, new Identity());
        e = Assert.Single(allowed.Errors);
        Assert.Equal(("f", UserFilters.NotAllowedCode, "Filter 'label' is not allowed: it is calculated on read and has no column."),
            (e.Parameter, e.Code, e.Message));
    }

    [Fact]
    public void Named_query_selecting_label_is_an_invalid_model()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            QueryResolver.NamedQuery(Model, Query("Bad"), new ListRequest(), new Identity()));
        Assert.Contains("calculated on read", ex.Message);
    }

    [Fact]
    public void Body_with_premium_is_readOnly_calculated()
    {
        using var doc = JsonDocument.Parse("""{ "sku": "TV-55", "name": "OLED", "price": "1299.00", "premium": true }""");
        var r = FieldRules.Validate(Product, doc.RootElement);
        var e = Assert.Single(r.Errors);
        Assert.Equal(("premium", "readOnly", "Premium is calculated and cannot be set."), (e.Field, e.Code, e.Message));
        Assert.False(r.Values.ContainsKey("premium"));
        Assert.False(r.Values.ContainsKey("label"));
    }

    [Fact]
    public void Body_with_label_is_readOnly_calculated_and_generated_fields_keep_their_message()
    {
        using var doc = JsonDocument.Parse("""{ "id": 3, "sku": "TV-55", "name": "OLED", "price": "1.00", "label": "x" }""");
        var r = FieldRules.Validate(Product, doc.RootElement);
        Assert.Equal(
            [("id", "readOnly", "Id is generated and cannot be set."), ("label", "readOnly", "Label is calculated and cannot be set.")],
            r.Errors.Select(e => (e.Field!, e.Code, e.Message)).OrderBy(x => x.Item1));
    }

    [Fact]
    public void Body_without_computed_fields_is_valid_and_has_no_computed_values()
    {
        using var doc = JsonDocument.Parse("""{ "sku": "TV-55", "name": "OLED", "price": "1299.00" }""");
        var r = FieldRules.Validate(Product, doc.RootElement);
        Assert.True(r.IsValid);
        Assert.Equal(["name", "price", "sku"], r.Values.Keys.Order(StringComparer.Ordinal));
    }
}
