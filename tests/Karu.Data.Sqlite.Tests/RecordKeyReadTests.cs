using System.Text;
using Karu.Data.Dialect;
using Karu.Data.Sqlite;
using Karu.Data.SqlKata;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Tests;

namespace Karu.Data.Sqlite.Tests;

/// <summary>add-record-keys 6.1 and 6.2 on SQLite: the shared <see cref="RecordKeyReadScenarios"/> over tables created in the
/// test, the value converter per key type, and the golden SQL of key reads.</summary>
public sealed class RecordKeyReadTests : IDisposable
{
    private const string Uuid = "3f2a9c1e-8d4b-4e6a-9b1c-5d7e0a2f4c68";

    readonly TestSupport.TempDb db = new();
    RecordKeyReadScenarios Scenarios() => new(new(db.Provider, db.Open, false));
    public void Dispose() => db.Dispose();

    [Fact] public void Lists_write_ids_by_key_type() => Scenarios().Lists_write_ids_by_key_type();
    [Fact] public void Uuids_read_lowercase_and_defaults_fill_the_key() => Scenarios().Uuids_read_lowercase_and_defaults_fill_the_key();
    [Fact] public void References_show_the_target_key_and_display() => Scenarios().References_show_the_target_key_and_display();
    [Fact] public void Get_by_key_is_exact() => Scenarios().Get_by_key_is_exact();
    [Fact] public void Exists_counts_by_key() => Scenarios().Exists_counts_by_key();
    [Fact] public void Sorting_by_the_string_key_is_byte_order() => Scenarios().Sorting_by_the_string_key_is_byte_order();
    [Fact] public void Lookup_orders_by_display_and_matches_a_key() => Scenarios().Lookup_orders_by_display_and_matches_a_key();
    [Fact] public void Parameters_and_filters_take_a_uuid_reference() => Scenarios().Parameters_and_filters_take_a_uuid_reference();
    [Fact] public void Row_filters_take_string_values_for_key_references() => Scenarios().Row_filters_take_string_values_for_key_references();
    [Fact] public void Matching_and_unique_checks_bind_keys() => Scenarios().Matching_and_unique_checks_bind_keys();
    [Fact] public void Snapshots_and_referenced_by_read_keys() => Scenarios().Snapshots_and_referenced_by_read_keys();

    // ---- value converter ---------------------------------------------------------------------------------------

    private static readonly SqliteValueConverter Values = new();
    private static readonly FieldDef UuidId = FieldDef.ForMappedId("shipper_id", null, KeyType.Uuid);
    private static readonly FieldDef StringId = FieldDef.ForMappedId("TerritoryCode", "varchar(20)", KeyType.String);
    private static readonly FieldDef IntId = FieldDef.ForMappedId("depot_id");

    private static FieldDef Ref(KeyType type) =>
        new("owner", FieldType.Ref, "owner_id", Label.ForField("sales", "Depot", "owner"), mapped: true,
            target: new ReferenceTarget("Sales.Owner", "owners", null, "owner_id", Mapped: true, KeyType: type));

    [Fact]
    public void A_uuid_key_is_text_both_ways_and_reads_back_lowercase()
    {
        Assert.Equal(Uuid, Values.ToDb(UuidId, Uuid));
        Assert.Equal(Uuid, Values.ToDb(UuidId, Guid.Parse(Uuid)));
        Assert.Equal(Uuid, Values.ToDb(UuidId, RecordKey.Of(Guid.Parse(Uuid))));
        Assert.Equal(Uuid, Values.ToQueryParameter(Ref(KeyType.Uuid), Uuid));
        Assert.Equal(Uuid, Values.FromDb(UuidId, Uuid));
        Assert.Equal(Uuid, Values.FromDb(UuidId, Uuid.ToUpperInvariant()));
        Assert.Equal(Uuid, Values.FromDb(Ref(KeyType.Uuid), Uuid.ToUpperInvariant()));
        Assert.Null(Values.FromDb(Ref(KeyType.Uuid), null));
    }

    [Theory]
    [InlineData("3F2A9C1E-8D4B-4E6A-9B1C-5D7E0A2F4C68")]
    [InlineData("3f2a9c1e8d4b4e6a9b1c5d7e0a2f4c68")]
    [InlineData("not-a-uuid")]
    [InlineData("")]
    public void A_uuid_key_value_that_is_not_canonical_is_refused(string text)
    {
        Assert.Throws<ValueConversionException>(() => Values.ToDb(UuidId, text));
        Assert.Throws<ValueConversionException>(() => Values.ToDb(Ref(KeyType.Uuid), text));
    }

    [Fact]
    public void A_uuid_key_refuses_a_number_and_a_stored_number()
    {
        Assert.Throws<ValueConversionException>(() => Values.ToDb(UuidId, 5L));
        Assert.Throws<ValueConversionException>(() => Values.FromDb(UuidId, 5L));
        Assert.Throws<ValueConversionException>(() => Values.FromDb(UuidId, "nope"));
    }

    [Fact]
    public void A_string_key_is_text_as_it_is()
    {
        Assert.Equal("EU/WEST,2", Values.ToDb(StringId, "EU/WEST,2"));
        Assert.Equal("EU/WEST,2", Values.ToDb(StringId, RecordKey.Of("EU/WEST,2")));
        Assert.Equal("EU/WEST,2", Values.ToDb(Ref(KeyType.String), "EU/WEST,2"));
        Assert.Equal("A ", Values.FromDb(StringId, "A "));
        Assert.Equal("Zürich", Values.FromDb(Ref(KeyType.String), "Zürich"));
        Assert.Throws<ValueConversionException>(() => Values.ToDb(StringId, ""));
        Assert.Throws<ValueConversionException>(() => Values.ToDb(StringId, 5L));
        Assert.Throws<ValueConversionException>(() => Values.FromDb(StringId, 5L));
    }

    [Fact]
    public void An_integer_key_stays_a_long()
    {
        Assert.Equal(7L, Values.ToDb(IntId, 7L));
        Assert.Equal(7L, Values.ToDb(IntId, RecordKey.Of(7L)));
        Assert.Equal(7L, Values.ToDb(Ref(KeyType.Int), 7));
        Assert.Equal(7L, Values.FromDb(IntId, 7L));
        Assert.Equal(7L, Values.FromDb(Ref(KeyType.Int), 7L));
        Assert.Throws<ValueConversionException>(() => Values.FromDb(IntId, "7"));
    }

    // ---- golden SQL --------------------------------------------------------------------------------------------

    public static TheoryData<string> GoldenCases() => new(RecordKeyReadScenarios.GoldenNames.ToArray());

    [Theory]
    [MemberData(nameof(GoldenCases))]
    public void Key_read_sql_matches_golden(string name)
    {
        var actual = RecordKeyReadScenarios.GoldenSql(name, new SqlKataQueryCompiler(KataDialect.Sqlite), Values);
        var path = Path.Combine(TestSupport.GoldenDir, name + ".sqlite.sql");
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1") File.WriteAllText(path, actual, new UTF8Encoding(false));
        Assert.True(File.Exists(path), $"Missing golden file {path}; run with KARU_UPDATE_GOLDEN=1 to create it.");
        var expected = File.ReadAllText(path);
        Assert.True(expected == actual, $"Golden differs for {name}.{Environment.NewLine}--- expected{Environment.NewLine}{expected}{Environment.NewLine}--- actual{Environment.NewLine}{actual}");
    }

    [Fact]
    public void SQLite_never_adds_a_collation_to_a_key_sort()
    {
        foreach (var name in RecordKeyReadScenarios.GoldenNames)
            Assert.DoesNotContain("COLLATE", RecordKeyReadScenarios.GoldenSql(name, new SqlKataQueryCompiler(KataDialect.Sqlite), Values), StringComparison.Ordinal);
    }
}
