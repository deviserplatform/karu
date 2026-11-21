using Karu.Data.Dialect;
using Karu.Data.Migrations;
using Karu.Data.Platform;
using Karu.Metamodel;

namespace Karu.Data.Tests.Migrations;

/// <summary>add-ci-and-governance D2: every difference line of <see cref="MigrationCheck.Check"/>, section by section.</summary>
public sealed class MigrationCheckTests : IDisposable
{
    const string Hint = "run karu migrations add <folder> to write the migration and snapshot";

    readonly string _tmp = Path.Combine(Path.GetTempPath(), "karu-check-" + Guid.NewGuid().ToString("N"));
    string Migrations => Path.Combine(_tmp, "migrations");
    string SnapshotFile => Path.Combine(Migrations, ModelSnapshot.FileName);

    public MigrationCheckTests() => Directory.CreateDirectory(Migrations);

    public void Dispose()
    {
        try { Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    // ---- fixtures -------------------------------------------------------------------------------------------------

    static FieldDef F(string name, FieldType type = FieldType.String, bool required = true, bool unique = false, string? renamedFrom = null) =>
        new(name, type, Naming.Column(name), Label.ForField("shop", "Item", name), required: required, unique: unique, renamedFrom: renamedFrom);

    static EntityDef Item(params FieldDef[] fields) => new("shop", "Item", fields);

    static EntityDef Tag() => new("shop", "Tag", [F("label")]);

    static readonly FieldDef[] Base = [F("code"), F("name"), F("note", required: false)];

    static ModelSnapshot Snap(params EntityDef[] entities) => ModelSnapshot.From(entities);

    static ModelSnapshot Edit(ModelSnapshot s, string entity, string column, Func<SnapshotColumn, SnapshotColumn> change) =>
        new([.. s.Tables.Select(t => t.Entity != entity ? t : t with { Columns = [.. t.Columns.Select(c => c.Name == column ? change(c) : c)] })]);

    void WriteSnapshot(ModelSnapshot s) => File.WriteAllText(SnapshotFile, s.ToJson());

    void Scripts(string dialect, params string[] names)
    {
        var dir = Path.Combine(Migrations, dialect);
        Directory.CreateDirectory(dir);
        foreach (var n in names) File.WriteAllText(Path.Combine(dir, n), "-- script\n");
    }

    void Script(string dialect, string name, string text)
    {
        var dir = Path.Combine(Migrations, dialect);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, name), text);
    }

    /// <summary>Both dialects hold the same one script, so that only the snapshot sections speak.</summary>
    void AlignedScripts() { Scripts("sqlite", "0001_create_shop.sql"); Scripts("postgresql", "0001_create_shop.sql"); }

    IReadOnlyList<string> Check(ModelSnapshot current, params string[] dialects) =>
        MigrationCheck.Check([.. (dialects.Length == 0 ? ["sqlite", "postgresql"] : dialects).Select(d => (IDialectProvider)new Named(d))], Migrations, current).Differences;

    /// <summary>Stores <paramref name="stored"/>, aligns the scripts, and checks <paramref name="current"/>.</summary>
    IReadOnlyList<string> Compare(ModelSnapshot stored, ModelSnapshot current)
    {
        WriteSnapshot(stored);
        AlignedScripts();
        return Check(current);
    }

    // ---- section 1 and 2: snapshot against model ------------------------------------------------------------------

    [Fact]
    public void Matching_snapshot_and_aligned_scripts_pass()
    {
        var s = Snap(Item(Base));
        Assert.Empty(Compare(s, s));
        Assert.True(MigrationCheck.Check([new Named("sqlite"), new Named("postgresql")], Migrations, s).Matches);
    }

    [Fact]
    public void Added_entity_is_named_and_followed_by_the_hint()
    {
        Assert.Equal(["Shop.Tag: entity added", Hint], Compare(Snap(Item(Base)), Snap(Item(Base), Tag())));
    }

    [Fact]
    public void Removed_entity_is_named()
    {
        Assert.Equal(["Shop.Tag: entity removed", Hint], Compare(Snap(Item(Base), Tag()), Snap(Item(Base))));
    }

    [Fact]
    public void Renamed_table_is_named_with_both_tables()
    {
        var stored = Snap(Item(Base));
        stored = new([.. stored.Tables.Select(t => t with { Table = "shop_article" })]);
        Assert.Equal(["Shop.Item: table renamed from shop_article to shop_item", Hint], Compare(stored, Snap(Item(Base))));
    }

    [Fact]
    public void Added_and_removed_fields_use_qualified_names()
    {
        Assert.Equal(["Shop.Item.ean: field added", Hint], Compare(Snap(Item(Base)), Snap(Item([.. Base, F("ean")]))));
        Assert.Equal(["Shop.Item.note: field removed", Hint], Compare(Snap(Item(Base)), Snap(Item(F("code"), F("name")))));
    }

    [Fact]
    public void RenamedFrom_gives_one_line_and_no_added_or_removed_pair()
    {
        var current = Snap(Item(F("code"), F("title", renamedFrom: "name"), F("note", required: false)));
        var lines = Compare(Snap(Item(Base)), current);
        Assert.Equal(["Shop.Item.title: renamed from name", Hint], lines);
    }

    [Fact]
    public void Rename_with_an_attribute_change_adds_the_attribute_line_under_the_new_name()
    {
        var current = Snap(Item(F("code"), F("title", required: false, renamedFrom: "name"), F("note", required: false)));
        Assert.Equal(["Shop.Item.title: renamed from name", "Shop.Item.title: required changed from true to false", Hint],
            Compare(Snap(Item(Base)), current));
    }

    [Fact]
    public void RenamedFrom_naming_a_column_that_is_not_removed_is_not_a_rename()
    {
        // 'code' still exists, so title cannot come from it: one added, nothing removed (AlterDiff's rule).
        var current = Snap(Item(F("code"), F("name"), F("note", required: false), F("title", renamedFrom: "code")));
        Assert.Equal(["Shop.Item.title: field added", Hint], Compare(Snap(Item(Base)), current));
    }

    [Fact]
    public void Value_part_rename_is_one_line_with_stored_column_names()
    {
        var stored = Snap(CustomerModel.Customer(CustomerModel.Address(city: "town")));
        var current = Snap(CustomerModel.Customer(CustomerModel.Address(cityRenamedFrom: "town")));
        Assert.Equal(["Customers.Customer.billing.city: renamed from billing.town", Hint], Compare(stored, current));
    }

    [Fact]
    public void Value_field_rename_pairs_every_part()
    {
        var stored = Snap(CustomerModel.Customer());
        var current = Snap(CustomerModel.Customer(billing: "invoice", billingRenamedFrom: "billing"));
        var lines = Compare(stored, current);
        Assert.Equal(["Customers.Customer.invoice.line1: renamed from billing.line1",
            "Customers.Customer.invoice.line2: renamed from billing.line2",
            "Customers.Customer.invoice.city: renamed from billing.city", Hint], lines);
    }

    [Fact]
    public void Each_attribute_change_is_its_own_line()
    {
        var current = Snap(Item(Base));
        var stored = Edit(current, "Shop.Item", "code", c => c with { Required = false });
        Assert.Equal(["Shop.Item.code: required changed from false to true", Hint], Compare(stored, current));

        stored = Edit(current, "Shop.Item", "code", c => c with { Unique = true });
        Assert.Equal(["Shop.Item.code: unique changed from true to false", Hint], Compare(stored, current));

        stored = Edit(current, "Shop.Item", "code", c => c with { FieldType = "int" });
        Assert.Equal(["Shop.Item.code: type changed from int to string", Hint], Compare(stored, current));

        stored = Edit(current, "Shop.Item", "name", c => c with { Precision = 12, Scale = 3 });
        Assert.Equal(["Shop.Item.name: precision changed from 12 to 0", "Shop.Item.name: scale changed from 3 to 0", Hint], Compare(stored, current));

        stored = Edit(current, "Shop.Item", "note", c => c with { References = "shop_tag" });
        Assert.Equal(["Shop.Item.note: reference changed from shop_tag to none", Hint], Compare(stored, current));

        stored = Edit(current, "Shop.Item", "note", c => c with { Owner = true });
        Assert.Equal(["Shop.Item.note: owner changed from true to false", Hint], Compare(stored, current));
    }

    [Fact]
    public void Several_attributes_of_one_column_give_one_line_each_in_a_fixed_order()
    {
        var current = Snap(Item(Base));
        var stored = Edit(current, "Shop.Item", "code", c => c with { Required = false, Unique = true, FieldType = "int" });
        Assert.Equal(["Shop.Item.code: type changed from int to string", "Shop.Item.code: required changed from false to true",
            "Shop.Item.code: unique changed from true to false", Hint], Compare(stored, current));
    }

    [Fact]
    public void Several_differences_at_once_include_the_entity_removal()
    {
        var lines = Compare(Snap(Item(Base), Tag()), Snap(Item([.. Base, F("colour")])));
        Assert.Equal(["Shop.Item.colour: field added", "Shop.Tag: entity removed", Hint], lines);
    }

    [Fact]
    public void Missing_snapshot_counts_as_empty_and_names_every_entity()
    {
        AlignedScripts();
        Assert.False(File.Exists(SnapshotFile));
        Assert.Equal(["Shop.Item: entity added", "Shop.Tag: entity added", Hint], Check(Snap(Item(Base), Tag())));
    }

    [Fact]
    public void Missing_snapshot_and_empty_model_pass_without_scripts()
    {
        Assert.Empty(Check(ModelSnapshot.Empty));
    }

    [Fact]
    public void Formatting_only_difference_gets_the_formatting_line_and_no_hint()
    {
        var s = Snap(Item(Base));
        File.WriteAllText(SnapshotFile, s.ToJson().Replace("\n        { ", "\n            { "));
        AlignedScripts();
        Assert.Equal(["migrations/model-snapshot.json is not in the form karu migrations add writes (order or formatting); regenerate it"], Check(s));
    }

    [Fact]
    public void Column_order_change_is_reported_as_formatting()
    {
        var stored = Snap(Item(F("code"), F("name")));
        Assert.Equal(["migrations/model-snapshot.json is not in the form karu migrations add writes (order or formatting); regenerate it"],
            Compare(stored, Snap(Item(F("name"), F("code")))));
    }

    [Fact]
    public void Crlf_snapshot_is_normalised_like_migration_status()
    {
        var s = Snap(Item(Base));
        File.WriteAllText(SnapshotFile, s.ToJson().Replace("\n", "\r\n"));
        AlignedScripts();
        Assert.Empty(Check(s));
    }

    [Fact]
    public void Old_format_version_gives_the_regenerate_message_and_skips_the_comparison()
    {
        File.WriteAllText(SnapshotFile, "{ \"formatVersion\": 1, \"tables\": [] }");
        AlignedScripts();
        Assert.Equal([SnapshotFormatException.Text(1)], Check(Snap(Item(Base))));
        Assert.Contains("regenerate the migrations", SnapshotFormatException.Text(1));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("{ \"formatVersion\": 2 }")]
    [InlineData("")]
    public void Unreadable_snapshot_names_the_file_and_skips_the_comparison(string text)
    {
        File.WriteAllText(SnapshotFile, text);
        AlignedScripts();
        var line = Assert.Single(Check(Snap(Item(Base))));
        Assert.StartsWith("migrations/model-snapshot.json is not a valid snapshot: ", line);
    }

    [Fact]
    public void Check_leaves_every_file_untouched_and_creates_nothing()
    {
        WriteSnapshot(Snap(Item(Base)));
        AlignedScripts();
        string[] Files() => [.. Directory.GetFiles(_tmp, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];
        string[] Dirs() => [.. Directory.GetDirectories(_tmp, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];
        var files = Files(); var dirs = Dirs();
        var bytes = files.Select(File.ReadAllBytes).ToList();
        var stamps = files.Select(File.GetLastWriteTimeUtc).ToList();
        Assert.NotEmpty(Check(Snap(Item([.. Base, F("ean")]))));
        Assert.Equal(files, Files());
        Assert.Equal(dirs, Dirs());
        Assert.Equal(bytes, files.Select(File.ReadAllBytes).ToList());
        Assert.Equal(stamps, files.Select(File.GetLastWriteTimeUtc).ToList());
    }

    // ---- section 3: alignment by number ---------------------------------------------------------------------------

    [Fact]
    public void Missing_script_names_the_dialect_number_and_the_other_script()
    {
        var s = Snap(Item(Base));
        WriteSnapshot(s);
        Scripts("sqlite", "0001_create_shop.sql", "0002_add_ean.sql");
        Scripts("postgresql", "0001_create_shop.sql");
        Assert.Equal(["postgresql: no script numbered 0002 (sqlite: 0002_add_ean.sql)"], Check(s));
    }

    [Fact]
    public void Missing_script_in_the_first_dialect_is_named_too()
    {
        var s = Snap(Item(Base));
        WriteSnapshot(s);
        Scripts("sqlite", "0001_create_shop.sql");
        Scripts("postgresql", "0001_create_shop.sql", "0002_add_ean.sql");
        Assert.Equal(["sqlite: no script numbered 0002 (postgresql: 0002_add_ean.sql)"], Check(s));
    }

    [Fact]
    public void Same_number_with_different_names_names_both_scripts()
    {
        var s = Snap(Item(Base));
        WriteSnapshot(s);
        Scripts("sqlite", "0001_create_shop.sql", "0002_add_tax_number.sql");
        Scripts("postgresql", "0001_create_shop.sql", "0002_add_vat_number.sql");
        Assert.Equal(["0002: sqlite has 0002_add_tax_number.sql, postgresql has 0002_add_vat_number.sql"], Check(s));
    }

    [Fact]
    public void Two_scripts_with_one_number_are_named_and_numbers_are_ascending()
    {
        var s = Snap(Item(Base));
        WriteSnapshot(s);
        Scripts("sqlite", "0001_create_shop.sql", "0003_b.sql", "0003_a.sql");
        Scripts("postgresql", "0001_create_shop.sql", "0003_a.sql", "0004_c.sql");
        Assert.Equal([
            "sqlite: two scripts numbered 0003: 0003_a.sql, 0003_b.sql",
            "sqlite: no script numbered 0004 (postgresql: 0004_c.sql)",
        ], Check(s));
    }

    [Fact]
    public void Duplicate_numbers_do_not_also_report_a_name_mismatch()
    {
        var s = Snap(Item(Base));
        WriteSnapshot(s);
        Scripts("sqlite", "0001_create_shop.sql", "0001_other.sql");
        Scripts("postgresql", "0001_create_shop.sql");
        Assert.Equal(["sqlite: two scripts numbered 0001: 0001_create_shop.sql, 0001_other.sql"], Check(s));
    }

    [Fact]
    public void Only_declared_dialects_are_compared_and_undeclared_folders_are_ignored()
    {
        var s = Snap(Item(Base));
        WriteSnapshot(s);
        Scripts("sqlite", "0001_create_shop.sql");
        Scripts("postgresql", "0001_create_shop.sql", "0002_extra.sql");
        Script("postgresql", "0003_late.sql", "SELECT karu_review('x');\n");
        Assert.Empty(Check(s, "sqlite"));
    }

    [Fact]
    public void Declared_dialects_are_used_once_each()
    {
        var s = Snap(Item(Base));
        WriteSnapshot(s);
        Scripts("sqlite", "0001_create_shop.sql", "0002_x.sql");
        Assert.Empty(Check(s, "sqlite", "sqlite"));
    }

    [Fact]
    public void Non_script_files_are_not_scripts()
    {
        var s = Snap(Item(Base));
        WriteSnapshot(s);
        AlignedScripts();
        File.WriteAllText(Path.Combine(Migrations, "sqlite", "notes.txt"), "x");
        File.WriteAllText(Path.Combine(Migrations, "sqlite", "readme.sql"), "x");
        Assert.Empty(Check(s));
    }

    [Fact]
    public void Snapshot_with_tables_and_empty_folders_fails_per_dialect()
    {
        var s = Snap(Item(Base));
        WriteSnapshot(s);
        Directory.CreateDirectory(Path.Combine(Migrations, "sqlite"));
        Assert.Equal(["the snapshot lists tables but migrations/sqlite/ holds no script",
            "the snapshot lists tables but migrations/postgresql/ holds no script"], Check(s));
    }

    [Fact]
    public void Empty_snapshot_with_empty_folders_passes()
    {
        WriteSnapshot(ModelSnapshot.Empty);
        Assert.Empty(Check(ModelSnapshot.Empty));
    }

    // ---- section 4: placeholders ----------------------------------------------------------------------------------

    [Fact]
    public void Placeholder_in_one_dialect_names_that_script_and_its_lines_only()
    {
        var s = Snap(Item(Base));
        WriteSnapshot(s);
        Scripts("sqlite", "0001_create_shop.sql");
        Script("postgresql", "0001_create_shop.sql", "-- generated\nALTER TABLE t ADD c text;\nUPDATE t SET c = karu_review('value', 'text');\nUPDATE t SET d = karu_review('x');\n");
        Assert.Equal(["postgresql/0001_create_shop.sql: karu_review placeholder on line(s) 3, 4; replace each call with SQL"], Check(s));
    }

    [Fact]
    public void Placeholder_only_in_comments_and_literals_passes()
    {
        var s = Snap(Item(Base));
        WriteSnapshot(s);
        Scripts("sqlite", "0001_create_shop.sql");
        Script("postgresql", "0001_create_shop.sql", "-- was karu_review('x')\n/* karu_review(\n) */\nSELECT 'karu_review(' ;\n");
        Assert.Empty(Check(s));
    }

    [Fact]
    public void Every_section_runs_even_when_earlier_ones_found_differences()
    {
        File.WriteAllText(SnapshotFile, "{ not json");
        Scripts("sqlite", "0001_create_shop.sql", "0002_a.sql");
        Script("postgresql", "0001_create_shop.sql", "SELECT karu_review('x');\n");
        var lines = Check(Snap(Item(Base)));
        Assert.Equal(3, lines.Count);
        Assert.StartsWith("migrations/model-snapshot.json is not a valid snapshot: ", lines[0]);
        Assert.Equal("postgresql: no script numbered 0002 (sqlite: 0002_a.sql)", lines[1]);
        Assert.Equal("postgresql/0001_create_shop.sql: karu_review placeholder on line(s) 1; replace each call with SQL", lines[2]);
    }

    // ---- AlterDiff.RenameCandidates -------------------------------------------------------------------------------

    [Fact]
    public void RenameCandidates_of_a_plain_field_is_its_renamedFrom_only()
    {
        Assert.Empty(AlterDiff.RenameCandidates(F("title"), null));
        Assert.Equal(["name"], AlterDiff.RenameCandidates(F("title", renamedFrom: "name"), null));
    }

    [Fact]
    public void RenameCandidates_of_a_value_part_follow_the_priority_order()
    {
        var vo = CustomerModel.Address(cityRenamedFrom: "town");
        var field = CustomerModel.Value("Customer", "invoice", vo, renamedFrom: "billing");
        var city = field.Parts.Single(p => p.Name == "city");
        var line1 = field.Parts.Single(p => p.Name == "line1");
        Assert.Equal(["billing.town", "billing.city", "invoice.town"], AlterDiff.RenameCandidates(field, city));
        Assert.Equal(["billing.line1"], AlterDiff.RenameCandidates(field, line1));
        var plain = CustomerModel.Value("Customer", "billing", vo);
        Assert.Equal(["billing.town"], AlterDiff.RenameCandidates(plain, plain.Parts.Single(p => p.Name == "city")));
        Assert.Empty(AlterDiff.RenameCandidates(plain, plain.Parts.Single(p => p.Name == "line1")));
    }

    /// <summary>A provider that knows only its name; the check must never touch anything else.</summary>
    sealed class Named(string name) : IDialectProvider
    {
        static Exception Unexpected() => new InvalidOperationException("The check reads only the dialect name.");
        public string Name { get; } = name;
        public DialectLimits Limits => throw Unexpected();
        public IConnectionFactory Connections => throw Unexpected();
        public IQueryCompiler QueryCompiler => throw Unexpected();
        public IValueConverter Values => throw Unexpected();
        public ITypeMapper Types => throw Unexpected();
        public IDdlGenerator Ddl => throw Unexpected();
        public IWriteBuilder Writes => throw Unexpected();
        public IDbErrorMapper Errors => throw Unexpected();
        public IJournalSql Journal => throw Unexpected();
        public IMigrationSessionSql MigrationSession => throw Unexpected();
        public IPlatformMigrationProvider PlatformMigrations => throw Unexpected();
        public IPlatformSql PlatformSql => throw Unexpected();
        public void RegisterTypeHandlers() => throw Unexpected();
    }
}
