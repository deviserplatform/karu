using Karu.Data.Migrations;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.Tests.Migrations;

/// <summary>The diff of existing entities (add-alter-migrations D5, D6, D8, D9). The old side is always parsed from
/// JSON, so it has no <see cref="SnapshotTable.Source"/>, as in <c>karu migrations add</c>.</summary>
public class AlterDiffTests
{
    const string T = "catalogue_product";

    static Label L(string name) => Label.ForField("catalogue", "Product", name);

    static FieldDef S(string name, bool required = true, bool unique = false, string? renamedFrom = null) =>
        new(name, FieldType.String, Naming.Column(name), L(name), required, unique, renamedFrom: renamedFrom);

    static FieldDef I(string name, bool required = true, bool unique = false, string? renamedFrom = null) =>
        new(name, FieldType.Int, Naming.Column(name), L(name), required, unique, renamedFrom: renamedFrom);

    static FieldDef D(string name, int precision, int scale, bool required = true) =>
        new(name, FieldType.Decimal, Naming.Column(name), L(name), required, precision: precision, scale: scale);

    static FieldDef En(string name, string[] values, string? @default = null, bool required = true) =>
        new(name, FieldType.Enum, Naming.Column(name), L(name), required, enumValues: values, defaultValue: @default);

    static FieldDef R(string name, string entity, bool required = true, string? renamedFrom = null) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), L(name), required,
            target: new ReferenceTarget($"Catalogue.{entity}", Naming.Table("catalogue", entity)), renamedFrom: renamedFrom);

    static EntityDef E(string name, params FieldDef[] fields) => new("catalogue", name, fields);
    static EntityDef Brand() => E("Brand", S("name", unique: true));
    static EntityDef Category() => E("Category", S("name", unique: true), R("parent", "Category", required: false));

    static readonly string[] Statuses = ["Draft", "Active", "Discontinued"];

    /// <summary>The sample's Catalogue.Product (samples/backoffice), code-built.</summary>
    static FieldDef[] SampleFields() =>
    [
        S("sku", unique: true), S("name"), R("brand", "Brand"), R("category", "Category"), D("price", 12, 2),
        I("warrantyMonths"), En("status", Statuses, "Draft"),
    ];

    static FieldDef[] Replace(FieldDef[] fields, string name, FieldDef? with) =>
        [.. fields.SelectMany(f => f.Name != name ? [f] : with is null ? Array.Empty<FieldDef>() : [with])];

    static ModelSnapshot Parsed(params EntityDef[] entities) => ModelSnapshot.Parse(ModelSnapshot.From(entities).ToJson());

    static SnapshotDiffResult Diff(EntityDef[] old, EntityDef[] @new) =>
        SnapshotDiff.Compare(Parsed(old), ModelSnapshot.From(@new));

    /// <summary>Diff of the sample catalogue whose Product fields are <paramref name="oldProduct"/> and
    /// <paramref name="newProduct"/>.</summary>
    static SnapshotDiffResult DiffProduct(FieldDef[] oldProduct, FieldDef[] newProduct) =>
        Diff([E("Product", oldProduct), Brand(), Category()], [E("Product", newProduct), Brand(), Category()]);

    static AlterTable Alter(SnapshotDiffResult r)
    {
        Assert.Empty(r.Unsupported);
        return Assert.IsType<AlterTable>(Assert.Single(r.Operations));
    }

    /// <summary>A readable form of a column change, for exact list comparisons.</summary>
    static string Show(ColumnChange c) => c switch
    {
        AddColumn a => $"add {a.Field.Column} {a.Fill}",
        DropColumn d => $"drop {d.Old.Column}",
        AlterColumn a => $"alter {a.Old.Column}->{a.Field.Column} {a.Conversion.Kind}" +
                         (a.Conversion.Reason is null ? "" : $" '{a.Conversion.Reason}'") +
                         (a.Conversion.FillNullsWith is null ? "" : $" fill {a.Conversion.FillNullsWith}"),
        _ => c.ToString()!,
    };

    static string[] Shown(AlterTable a) => [.. a.Columns.Select(Show)];

    // ---- 4.1 matching by name and by renamedFrom ----

    [Fact]
    public void Old_field_is_rebuilt_from_the_snapshot_column()
    {
        var snapshot = Parsed(E("Product", SampleFields()), Brand(), Category());
        var cols = snapshot.Tables[0].Columns.ToDictionary(c => c.Name);

        var price = AlterDiff.OldField(cols["price"], snapshot);
        Assert.Equal(("price", FieldType.Decimal, "price", true, false, 12, 2), (price.Name, price.Type, price.Column, price.Required, price.Unique, price.Precision, price.Scale));
        Assert.Equal(new Label("price", "price"), price.Label);
        Assert.Null(price.RenamedFrom);

        var brand = AlterDiff.OldField(cols["brand"], snapshot);
        Assert.Equal(("brand_id", FieldType.Ref), (brand.Column, brand.Type));
        Assert.Equal(new ReferenceTarget("Catalogue.Brand", "catalogue_brand"), brand.Target);

        var sku = AlterDiff.OldField(cols["sku"], snapshot);
        Assert.True(sku.Unique);
        Assert.Equal(FieldType.Enum, AlterDiff.OldField(cols["status"], snapshot).Type);
        Assert.Equal("warranty_months", AlterDiff.OldField(cols["warrantyMonths"], snapshot).Column);
    }

    [Fact]
    public void D12_product_change_gives_exactly_the_contract_operation()
    {
        var oldEntities = new[] { E("Product", SampleFields()), Brand(), Category() };
        var newProduct = E("Product",
            S("sku", unique: true), S("name", unique: true), R("brand", "Brand"), R("category", "Category"), D("price", 15, 2),
            I("warrantyPeriod", renamedFrom: "warrantyMonths"), S("status"),
            new FieldDef("ean", FieldType.String, "ean", L("ean"), max: 13));
        var oldSnapshot = Parsed(oldEntities);
        var r = SnapshotDiff.Compare(oldSnapshot, ModelSnapshot.From([newProduct, Brand(), Category()]));

        var old = oldSnapshot.Tables[0].Columns.ToDictionary(c => c.Name, c => AlterDiff.OldField(c, oldSnapshot));
        var expected = new AlterTable(newProduct,
            "Catalogue.Product: add ean; rename warrantyMonths to warrantyPeriod; change price (decimal 12,2 to 15,2); change status (enum to string); unique name",
            [
                new AlterColumn(old["price"], newProduct.Field("price")!, new Conversion(ConversionKind.Cast)),
                new AlterColumn(old["warrantyMonths"], newProduct.Field("warrantyPeriod")!, new Conversion(ConversionKind.Same)),
                new AlterColumn(old["status"], newProduct.Field("status")!, new Conversion(ConversionKind.Same)),
                new AddColumn(newProduct.Field("ean")!, new FillNull()),
            ],
            [], [],
            [new CreateUniqueIndex(T, "name")]);
        Assert.Equal(expected, Alter(r));
        Assert.Equal(["Catalogue.Product"], r.AlteredEntities);
        Assert.Empty(r.NewEntities);
        Assert.Empty(r.Review);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Field_added_to_an_existing_entity()
    {
        var r = DiffProduct(SampleFields(), [.. SampleFields(), S("ean", required: false)]);
        var a = Alter(r);
        Assert.Equal(["add ean FillNull { }"], Shown(a));
        Assert.Equal("Catalogue.Product: add ean", a.Summary);
        Assert.Empty(a.DroppedIndexes);
        Assert.Empty(a.CreatedIndexes);
        Assert.Empty(r.Review);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Field_dropped_drops_its_indexes_and_warns()
    {
        var r = DiffProduct([.. SampleFields(), S("ean", required: false, unique: true)], SampleFields());
        var a = Alter(r);
        Assert.Equal(["drop ean"], Shown(a));
        Assert.Equal(["ux_catalogue_product_ean"], a.DroppedIndexes);
        Assert.Empty(a.CreatedIndexes);
        Assert.Equal("Catalogue.Product: drop ean (data lost)", a.Summary);
        Assert.Equal(["Catalogue.Product.ean: dropped; its data is lost"], r.Warnings);
    }

    [Fact]
    public void Field_renamed()
    {
        var r = DiffProduct(SampleFields(), Replace(SampleFields(), "warrantyMonths", I("warrantyPeriod", renamedFrom: "warrantyMonths")));
        var a = Alter(r);
        Assert.Equal(["alter warranty_months->warranty_period Same"], Shown(a));
        Assert.True(((AlterColumn)a.Columns[0]).IsRename);
        Assert.Equal("Catalogue.Product: rename warrantyMonths to warrantyPeriod", a.Summary);
        Assert.Empty(r.Warnings);
        Assert.Empty(a.DroppedIndexes);
        Assert.Empty(a.CreatedIndexes);
    }

    [Fact]
    public void Reference_field_renamed_renames_its_index()
    {
        var r = DiffProduct(SampleFields(), Replace(SampleFields(), "brand", R("maker", "Brand", renamedFrom: "brand")));
        var a = Alter(r);
        Assert.Equal(["alter brand_id->maker_id Same"], Shown(a));
        var alter = (AlterColumn)a.Columns[0];
        Assert.Equal("catalogue_brand", alter.Old.Target!.Table);
        Assert.Equal("catalogue_brand", alter.Field.Target!.Table);
        Assert.Equal([("ix_catalogue_product_brand_id", "ix_catalogue_product_maker_id")], a.RenamedIndexes);
        Assert.Empty(a.DroppedIndexes);
        Assert.Empty(a.CreatedIndexes);
        Assert.Equal("Catalogue.Product: rename brand to maker", a.Summary);
    }

    [Fact]
    public void Hint_already_applied_has_no_changes()
    {
        var renamed = Replace(SampleFields(), "warrantyMonths", I("warrantyPeriod"));
        var hinted = Replace(SampleFields(), "warrantyMonths", I("warrantyPeriod", renamedFrom: "warrantyMonths"));
        var r = DiffProduct(renamed, hinted);
        Assert.False(r.HasChanges);
        Assert.Empty(r.Operations);
    }

    [Fact]
    public void Stale_hint_that_matches_nothing_is_a_plain_add()
    {
        var r = DiffProduct(SampleFields(), [.. SampleFields(), S("ean", required: false, renamedFrom: "legacyCode")]);
        var a = Alter(r);
        Assert.Equal(["add ean FillNull { }"], Shown(a));
        Assert.Equal("Catalogue.Product: add ean", a.Summary);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Hint_removed_after_the_rename_is_no_change()
    {
        var hinted = E("Product", Replace(SampleFields(), "warrantyMonths", I("warrantyPeriod", renamedFrom: "warrantyMonths")));
        var plain = E("Product", Replace(SampleFields(), "warrantyMonths", I("warrantyPeriod")));
        var withHint = ModelSnapshot.From([hinted, Brand(), Category()]).ToJson();
        var withoutHint = ModelSnapshot.From([plain, Brand(), Category()]).ToJson();
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(withHint), System.Text.Encoding.UTF8.GetBytes(withoutHint));

        var afterRename = ModelSnapshot.Parse(withHint);
        Assert.False(SnapshotDiff.Compare(afterRename, ModelSnapshot.From([plain, Brand(), Category()])).HasChanges);
        Assert.False(SnapshotDiff.Compare(afterRename, ModelSnapshot.From([hinted, Brand(), Category()])).HasChanges);
    }

    // ---- 4.2 indexes ----

    [Fact]
    public void Field_becomes_unique_creates_only_the_index()
    {
        var a = Alter(DiffProduct(SampleFields(), Replace(SampleFields(), "name", S("name", unique: true))));
        Assert.Empty(a.Columns);
        Assert.Equal([new CreateUniqueIndex(T, "name")], a.CreatedIndexes);
        Assert.Empty(a.DroppedIndexes);
        Assert.Equal("Catalogue.Product: unique name", a.Summary);
    }

    [Fact]
    public void Field_no_longer_unique_drops_only_the_index()
    {
        var a = Alter(DiffProduct(SampleFields(), Replace(SampleFields(), "sku", S("sku"))));
        Assert.Empty(a.Columns);
        Assert.Equal(["ux_catalogue_product_sku"], a.DroppedIndexes);
        Assert.Empty(a.CreatedIndexes);
        Assert.Equal("Catalogue.Product: not unique sku", a.Summary);
    }

    [Fact]
    public void Reference_field_added_creates_its_index()
    {
        var a = Alter(DiffProduct(SampleFields(), [.. SampleFields(), R("supplier", "Brand", required: false)]));
        Assert.Equal(["add supplier_id FillNull { }"], Shown(a));
        Assert.Equal("catalogue_brand", ((AddColumn)a.Columns[0]).Field.Target!.Table);
        Assert.Equal([new CreateIndex(T, "supplier_id")], a.CreatedIndexes);
        Assert.Equal("ix_catalogue_product_supplier_id", ((CreateIndex)a.CreatedIndexes[0]).IndexName);
    }

    [Fact]
    public void Renamed_unique_field_renames_its_unique_index()
    {
        var a = Alter(DiffProduct(SampleFields(), Replace(SampleFields(), "sku", S("code", unique: true, renamedFrom: "sku"))));
        Assert.Equal(["alter sku->code Same"], Shown(a));
        Assert.Equal([("ux_catalogue_product_sku", "ux_catalogue_product_code")], a.RenamedIndexes);
        Assert.Empty(a.DroppedIndexes);
        Assert.Empty(a.CreatedIndexes);
    }

    [Fact]
    public void Review_change_of_a_unique_field_drops_and_recreates_its_index()
    {
        var r = DiffProduct(SampleFields(), Replace(SampleFields(), "sku", I("sku", unique: true)));
        var a = Alter(r);
        Assert.Equal(["alter sku->sku Review 'string to int'"], Shown(a));
        Assert.Equal(["ux_catalogue_product_sku"], a.DroppedIndexes);
        Assert.Equal([new CreateUniqueIndex(T, "sku")], a.CreatedIndexes);
        Assert.Empty(a.RenamedIndexes);
        Assert.Equal(["Catalogue.Product.sku: string to int"], r.Review);
    }

    [Fact]
    public void Review_change_wins_over_a_rename_of_the_same_field()
    {
        var a = Alter(DiffProduct(SampleFields(), Replace(SampleFields(), "sku", I("code", unique: true, renamedFrom: "sku"))));
        Assert.Equal(["alter sku->code Review 'string to int'"], Shown(a));
        Assert.Equal(["ux_catalogue_product_sku"], a.DroppedIndexes);
        Assert.Empty(a.RenamedIndexes);
        Assert.Equal([new CreateUniqueIndex(T, "code")], a.CreatedIndexes);
    }

    [Fact]
    public void Cast_keeps_the_indexes_of_the_column()
    {
        var oldFields = Replace(SampleFields(), "sku", I("sku", unique: true));
        var a = Alter(DiffProduct(oldFields, Replace(SampleFields(), "sku", S("sku", unique: true))));
        Assert.Equal(["alter sku->sku Cast"], Shown(a));
        Assert.Empty(a.DroppedIndexes);
        Assert.Empty(a.CreatedIndexes);
    }

    // ---- 4.3 conversions, fills, summary ----

    [Fact]
    public void Enum_changed_to_a_reference_needs_review()
    {
        var oldFields = Replace(SampleFields(), "category", En("category", ["Audio", "Phones"]));
        var r = DiffProduct(oldFields, SampleFields());
        var a = Alter(r);
        Assert.Equal(["alter category->category_id Review 'enum to ref'"], Shown(a));
        Assert.Equal([new CreateIndex(T, "category_id")], a.CreatedIndexes);
        Assert.Equal("Catalogue.Product: change category (enum to ref)", a.Summary);
        Assert.Equal(["Catalogue.Product.category: enum to ref"], r.Review);
    }

    [Fact]
    public void Required_field_added_needs_a_value_for_existing_rows()
    {
        var r = DiffProduct(SampleFields(), [.. SampleFields(), S("ean")]);
        var a = Alter(r);
        Assert.Equal([$"add ean {new FillReview(Conversions.ValueForExistingRows)}"], Shown(a));
        Assert.Equal(["Catalogue.Product.ean: value for existing rows"], r.Review);
        Assert.Equal("Catalogue.Product: add ean", a.Summary);
    }

    [Fact]
    public void Required_enum_with_a_default_added_fills_the_default()
    {
        var a = Alter(DiffProduct(SampleFields(), [.. SampleFields(), En("grade", ["A", "B"], "A")]));
        Assert.Equal([$"add grade {new FillValue("A")}"], Shown(a));
    }

    [Fact]
    public void Narrower_decimal_needs_review()
    {
        var r = DiffProduct(SampleFields(), Replace(SampleFields(), "price", D("price", 12, 1)));
        var a = Alter(r);
        Assert.Equal(["alter price->price Review 'decimal 12,2 to 12,1'"], Shown(a));
        Assert.Equal(["Catalogue.Product.price: decimal 12,2 to 12,1"], r.Review);
        Assert.Equal("Catalogue.Product: change price (decimal 12,2 to 12,1)", a.Summary);
    }

    [Fact]
    public void Optional_enum_with_a_default_made_required_fills_nulls()
    {
        var oldFields = (FieldDef[])[.. SampleFields(), En("grade", ["A", "B"], "A", required: false)];
        var r = DiffProduct(oldFields, [.. SampleFields(), En("grade", ["A", "B"], "A")]);
        var a = Alter(r);
        Assert.Equal(["alter grade->grade Same fill A"], Shown(a));
        Assert.Equal("Catalogue.Product: required grade", a.Summary);
        Assert.Empty(r.Review);
    }

    [Fact]
    public void Reference_target_change_needs_review_with_qualified_names()
    {
        var r = DiffProduct(SampleFields(), Replace(SampleFields(), "brand", R("brand", "Category")));
        var a = Alter(r);
        Assert.Equal(["alter brand_id->brand_id Review 'ref Catalogue.Brand to ref Catalogue.Category'"], Shown(a));
        Assert.Equal("Catalogue.Product: change brand (ref Catalogue.Brand to ref Catalogue.Category)", a.Summary);
        Assert.Equal(["ix_catalogue_product_brand_id"], a.DroppedIndexes);
        Assert.Equal([new CreateIndex(T, "brand_id")], a.CreatedIndexes);
        Assert.Equal(["Catalogue.Product.brand: ref Catalogue.Brand to ref Catalogue.Category"], r.Review);
    }

    [Fact]
    public void Summary_lists_one_change_of_each_kind_grouped_by_kind()
    {
        FieldDef[] oldFields =
        [
            S("sku", unique: true), S("name"), D("price", 12, 2), I("warrantyMonths"), S("legacyCode"),
            S("gtin", required: false), D("weight", 10, 3),
        ];
        FieldDef[] newFields =
        [
            S("ean", required: false), S("sku"), S("name", required: false, unique: true), D("price", 15, 2),
            I("warrantyPeriod", renamedFrom: "warrantyMonths"), S("gtin"), D("weight", 10, 2),
        ];
        var r = Diff([E("Product", oldFields)], [E("Product", newFields)]);
        var a = Alter(r);
        Assert.Equal(
            "Catalogue.Product: add ean; drop legacyCode (data lost); rename warrantyMonths to warrantyPeriod; " +
            "change price (decimal 12,2 to 15,2); change weight (decimal 10,3 to 10,2); required gtin; optional name; " +
            "unique name; not unique sku",
            a.Summary);
        Assert.Equal(
        [
            "add ean FillNull { }", "alter name->name Same", "alter price->price Cast",
            "alter warranty_months->warranty_period Same", "alter gtin->gtin Same", "alter weight->weight Review 'decimal 10,3 to 10,2'",
            "drop legacy_code",
        ], Shown(a));
        Assert.Equal(["Catalogue.Product.weight: decimal 10,3 to 10,2"], r.Review);
        Assert.Equal(["ux_catalogue_product_sku"], a.DroppedIndexes);
        Assert.Equal([new CreateUniqueIndex(T, "name")], a.CreatedIndexes);
        Assert.Equal(
        [
            "Catalogue.Product.legacyCode: dropped; its data is lost",
            AlterDiff.PossibleRename("Catalogue.Product", "legacyCode", "ean"),
        ], r.Warnings);
    }

    [Fact]
    public void Renamed_and_changed_field_uses_the_new_name_in_change_and_required_clauses()
    {
        var oldFields = (FieldDef[])[.. SampleFields(), D("weight", 10, 2, required: false)];
        var a = Alter(DiffProduct(oldFields, [.. SampleFields(), new FieldDef("mass", FieldType.Decimal, "mass", L("mass"), required: true, precision: 12, scale: 2, renamedFrom: "weight")]));
        Assert.Equal("Catalogue.Product: rename weight to mass; change mass (decimal 10,2 to 12,2); required mass", a.Summary);
        Assert.Equal(["alter weight->mass Cast"], Shown(a));
    }

    // ---- 4.4 possible renames, ordering, refusals ----

    [Fact]
    public void Possible_rename_without_a_hint_is_drop_and_add_with_a_warning()
    {
        var r = DiffProduct(SampleFields(), Replace(SampleFields(), "warrantyMonths", I("warrantyPeriod", required: false)));
        var a = Alter(r);
        Assert.Equal(["add warranty_period FillNull { }", "drop warranty_months"], Shown(a));
        Assert.Equal("Catalogue.Product: add warrantyPeriod; drop warrantyMonths (data lost)", a.Summary);
        Assert.Equal(
        [
            "Catalogue.Product.warrantyMonths: dropped; its data is lost",
            "Catalogue.Product.warrantyMonths removed and warrantyPeriod added: if this is a rename, add `renamedFrom: warrantyMonths` " +
            "to warrantyPeriod, delete the new scripts, restore migrations/model-snapshot.json and run `karu migrations add` again",
        ], r.Warnings);
    }

    [Fact]
    public void Drop_and_add_of_different_types_is_not_a_possible_rename()
    {
        var r = DiffProduct(SampleFields(), Replace(SampleFields(), "warrantyMonths", S("warrantyText", required: false)));
        Assert.Equal(["Catalogue.Product.warrantyMonths: dropped; its data is lost"], r.Warnings);
    }

    [Fact]
    public void New_table_referenced_by_a_changed_entity_is_created_first()
    {
        var supplier = E("Supplier", S("name"));
        var r = Diff([E("Product", SampleFields()), Brand(), Category()],
            [E("Product", [.. SampleFields(), R("supplier", "Supplier", required: false)]), Brand(), Category(), supplier]);
        Assert.Empty(r.Unsupported);
        Assert.Equal(["Catalogue.Supplier"], r.NewEntities);
        Assert.Equal(["Catalogue.Product"], r.AlteredEntities);
        Assert.Equal("catalogue_supplier", Assert.IsType<CreateTable>(r.Operations[0]).Entity.Table);
        var alter = Assert.IsType<AlterTable>(r.Operations[^1]);
        Assert.Equal(["add supplier_id FillNull { }"], Shown(alter));
        Assert.Equal(1, r.Operations.Count(o => o is AlterTable));
    }

    [Fact]
    public void Altered_entities_follow_model_declaration_order()
    {
        var r = Diff([E("Product", SampleFields()), Brand(), Category()],
            [E("Product", [.. SampleFields(), S("ean", required: false)]), E("Brand", S("name", unique: true), S("country", required: false)), Category()]);
        Assert.Equal(["Catalogue.Product", "Catalogue.Brand"], r.AlteredEntities);
        Assert.Equal(["catalogue_product", "catalogue_brand"], r.Operations.Cast<AlterTable>().Select(a => a.Entity.Table));
    }

    [Fact]
    public void Entity_removed_is_refused()
    {
        var r = Diff([E("Product", SampleFields()), Brand(), Category()],
            [E("Product", Replace(SampleFields(), "brand", null)), Category()]);
        Assert.Equal(["Catalogue.Brand: entity removed"], r.Unsupported);
        Assert.Empty(r.Operations);
    }

    [Fact]
    public void Supported_change_beside_a_refused_one_gives_no_operations()
    {
        var r = Diff([E("Product", Replace(SampleFields(), "brand", null)), Brand()],
            [E("Product", [.. Replace(SampleFields(), "brand", null), S("ean", required: false)])]);
        Assert.Equal(["Catalogue.Brand: entity removed"], r.Unsupported);
        Assert.True(r.HasChanges);
        Assert.Empty(r.Operations);
        Assert.Empty(r.AlteredEntities);
        Assert.Empty(r.NewEntities);
        Assert.Empty(r.Review);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Table_renamed_is_refused()
    {
        var old = Parsed(E("Product", SampleFields()));
        var renamed = old.Tables[0] with { Table = "catalogue_item" };
        var r = SnapshotDiff.Compare(new ModelSnapshot([renamed]), ModelSnapshot.From([E("Product", SampleFields())]));
        Assert.Equal(["Catalogue.Product: table renamed from catalogue_item to catalogue_product"], r.Unsupported);
        Assert.Empty(r.Operations);
    }

    const string LongEntity = "WarehouseReplenishmentSchedule"; // table catalogue_warehouse_replenishment_schedule (42 bytes)

    static SnapshotDiffResult LongDiff(FieldDef oldField, FieldDef newField) =>
        Diff([E(LongEntity, oldField), Brand(), Category()], [E(LongEntity, newField), Brand(), Category()]);

    [Fact]
    public void Reference_rename_with_a_foreign_key_name_over_63_bytes_is_refused()
    {
        var r = LongDiff(R("supplier", "Brand"), R("preferredSupplier", "Brand", renamedFrom: "supplier"));
        var name = "catalogue_warehouse_replenishment_schedule_preferred_supplier_id_fkey";
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(name) > 63);
        Assert.Equal([$"Catalogue.{LongEntity}.preferredSupplier: foreign key name {name} is longer than 63 bytes"], r.Unsupported);
        Assert.Empty(r.Operations);
    }

    [Fact]
    public void Reference_change_that_needs_the_karu_new_foreign_key_name_is_checked()
    {
        // catalogue_warehouse_replenishment_schedule_maker_id_fkey is 56 bytes; the karu_new_ variant is 65.
        var r = LongDiff(R("maker", "Brand"), R("maker", "Category"));
        Assert.Equal(
            [$"Catalogue.{LongEntity}.maker: foreign key name catalogue_warehouse_replenishment_schedule_karu_new_maker_id_fkey is longer than 63 bytes"],
            r.Unsupported);
        Assert.Empty(r.Operations);
    }

    [Fact]
    public void Short_foreign_key_names_and_unchanged_references_are_not_refused()
    {
        Assert.Empty(LongDiff(R("maker", "Brand"), R("make", "Brand", renamedFrom: "maker")).Unsupported);
        // An unchanged long reference beside another change is not addressed by the script.
        var r = Diff([E(LongEntity, R("preferredSupplier", "Brand")), Brand()],
            [E(LongEntity, R("preferredSupplier", "Brand"), S("note", required: false)), Brand()]);
        Assert.Empty(r.Unsupported);
        Assert.Single(r.Operations);
    }
}
