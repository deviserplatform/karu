using System.Text;
using Karu.Data.Dialect;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Tests;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-record-keys 6.1 and 6.2 on PostgreSQL: the shared <see cref="RecordKeyReadScenarios"/> over tables created in
/// a fresh schema, the value converter per key type, and the golden SQL of key reads (<c>COLLATE "C"</c> for string
/// keys only).</summary>
public sealed class RecordKeyReadTests
{
    private const string Uuid = "3f2a9c1e-8d4b-4e6a-9b1c-5d7e0a2f4c68";

    static void Run(Action<RecordKeyReadScenarios> scenario)
    {
        using var schema = new PgSchema();
        scenario(new RecordKeyReadScenarios(new(schema.Provider, schema.Open, true)));
    }

    [PostgresFact] public void Lists_write_ids_by_key_type() => Run(s => s.Lists_write_ids_by_key_type());
    [PostgresFact] public void Uuids_read_lowercase_and_defaults_fill_the_key() => Run(s => s.Uuids_read_lowercase_and_defaults_fill_the_key());
    [PostgresFact] public void References_show_the_target_key_and_display() => Run(s => s.References_show_the_target_key_and_display());
    [PostgresFact] public void Get_by_key_is_exact() => Run(s => s.Get_by_key_is_exact());
    [PostgresFact] public void Exists_counts_by_key() => Run(s => s.Exists_counts_by_key());
    [PostgresFact] public void Sorting_by_the_string_key_is_byte_order() => Run(s => s.Sorting_by_the_string_key_is_byte_order());
    [PostgresFact] public void Lookup_orders_by_display_and_matches_a_key() => Run(s => s.Lookup_orders_by_display_and_matches_a_key());
    [PostgresFact] public void Parameters_and_filters_take_a_uuid_reference() => Run(s => s.Parameters_and_filters_take_a_uuid_reference());
    [PostgresFact] public void Row_filters_take_string_values_for_key_references() => Run(s => s.Row_filters_take_string_values_for_key_references());
    [PostgresFact] public void Matching_and_unique_checks_bind_keys() => Run(s => s.Matching_and_unique_checks_bind_keys());
    [PostgresFact] public void Snapshots_and_referenced_by_read_keys() => Run(s => s.Snapshots_and_referenced_by_read_keys());

    // ---- value converter (no server needed) --------------------------------------------------------------------

    private static readonly PostgreSqlValueConverter Values = new();
    private static readonly FieldDef UuidId = FieldDef.ForMappedId("shipper_id", "uuid", KeyType.Uuid);
    private static readonly FieldDef StringId = FieldDef.ForMappedId("TerritoryCode", "varchar(20)", KeyType.String);
    private static readonly FieldDef FixedId = FieldDef.ForMappedId("Code", "char(5)", KeyType.String);
    private static readonly FieldDef IntId = FieldDef.ForMappedId("depot_id");

    private static FieldDef Ref(KeyType type, string? physicalType = null) =>
        new("owner", FieldType.Ref, "owner_id", Label.ForField("sales", "Depot", "owner"), mapped: true, physicalType: physicalType,
            target: new ReferenceTarget("Sales.Owner", "owners", null, "owner_id", Mapped: true, KeyType: type));

    [Fact]
    public void A_uuid_key_binds_as_a_guid_and_reads_back_as_lowercase_text()
    {
        Assert.Equal(Guid.Parse(Uuid), Assert.IsType<Guid>(Values.ToDb(UuidId, Uuid)));
        Assert.Equal(Guid.Parse(Uuid), Assert.IsType<Guid>(Values.ToDb(UuidId, Guid.Parse(Uuid))));
        Assert.Equal(Guid.Parse(Uuid), Assert.IsType<Guid>(Values.ToDb(UuidId, RecordKey.Of(Guid.Parse(Uuid)))));
        Assert.Equal(Guid.Parse(Uuid), Assert.IsType<Guid>(Values.ToDb(Ref(KeyType.Uuid), Uuid)));
        Assert.Equal(Guid.Parse(Uuid), Assert.IsType<Guid>(Values.ToQueryParameter(Ref(KeyType.Uuid), Uuid)));
        Assert.Equal(Uuid, Values.FromDb(UuidId, Guid.Parse(Uuid)));
        Assert.Equal(Uuid, Values.FromDb(Ref(KeyType.Uuid), Guid.Parse(Uuid.ToUpperInvariant())));
        Assert.Equal(Uuid, Values.FromDb(UuidId, Uuid.ToUpperInvariant()));
        Assert.Null(Values.FromDb(Ref(KeyType.Uuid), DBNull.Value));
    }

    [Theory]
    [InlineData("3F2A9C1E-8D4B-4E6A-9B1C-5D7E0A2F4C68")]
    [InlineData("3f2a9c1e8d4b4e6a9b1c5d7e0a2f4c68")]
    [InlineData("not-a-uuid")]
    public void A_uuid_key_value_that_is_not_canonical_is_refused(string text)
    {
        Assert.Throws<ValueConversionException>(() => Values.ToDb(UuidId, text));
        Assert.Throws<ValueConversionException>(() => Values.ToDb(Ref(KeyType.Uuid), text));
    }

    [Fact]
    public void A_uuid_key_refuses_a_number()
    {
        Assert.Throws<ValueConversionException>(() => Values.ToDb(UuidId, 5L));
        Assert.Throws<ValueConversionException>(() => Values.FromDb(UuidId, 5L));
    }

    [Fact]
    public void A_string_key_is_text_and_a_char_n_key_is_trimmed_on_read()
    {
        Assert.Equal("EU/WEST,2", Values.ToDb(StringId, "EU/WEST,2"));
        Assert.Equal("EU/WEST,2", Values.ToDb(Ref(KeyType.String), RecordKey.Of("EU/WEST,2")));
        Assert.Equal("A ", Values.FromDb(StringId, "A "));
        Assert.Equal("AB", Values.FromDb(FixedId, "AB   "));
        Assert.Equal("AB", Values.FromDb(Ref(KeyType.String, "char(5)"), "AB   "));
        Assert.Throws<ValueConversionException>(() => Values.ToDb(StringId, ""));
        Assert.Throws<ValueConversionException>(() => Values.ToDb(StringId, 5L));
        Assert.Throws<ValueConversionException>(() => Values.FromDb(StringId, 5L));
    }

    [Fact]
    public void An_integer_key_stays_a_long()
    {
        Assert.Equal(7L, Values.ToDb(IntId, 7L));
        Assert.Equal(7L, Values.ToDb(IntId, RecordKey.Of(7L)));
        Assert.Equal(7L, Values.FromDb(IntId, 7L));
        Assert.Equal(7L, Values.FromDb(Ref(KeyType.Int), 7));
        Assert.Throws<ValueConversionException>(() => Values.FromDb(IntId, "7"));
    }

    // ---- golden SQL --------------------------------------------------------------------------------------------

    public static TheoryData<string> GoldenCases() => new(RecordKeyReadScenarios.GoldenNames.ToArray());

    private static string Golden(string name)
    {
        using var provider = new PostgreSqlProvider(null);
        return RecordKeyReadScenarios.GoldenSql(name, provider.QueryCompiler, provider.Values);
    }

    [Theory]
    [MemberData(nameof(GoldenCases))]
    public void Key_read_sql_matches_golden(string name)
    {
        var actual = Golden(name);
        var path = Path.Combine(TestSupport.GoldenDir, name + ".postgresql.sql");
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1") File.WriteAllText(path, actual, new UTF8Encoding(false));
        Assert.True(File.Exists(path), $"Missing golden file {path}; run with KARU_UPDATE_GOLDEN=1 to create it.");
        var expected = File.ReadAllText(path);
        Assert.True(expected == actual, $"Golden differs for {name}.{Environment.NewLine}--- expected{Environment.NewLine}{expected}{Environment.NewLine}--- actual{Environment.NewLine}{actual}");
    }

    [Fact]
    public void The_collation_tie_break_appears_for_string_keys_only()
    {
        string[] stringKeyed = ["key_zone_list", "key_zone_list_desc", "key_zone_lookup", "key_territory_by_shipper", "key_territory_filtered"];
        foreach (var name in RecordKeyReadScenarios.GoldenNames)
        {
            var sql = Golden(name);
            if (stringKeyed.Contains(name)) Assert.Contains("COLLATE \"C\"", sql, StringComparison.Ordinal);
            else Assert.DoesNotContain("COLLATE", sql, StringComparison.Ordinal);
        }
        Assert.Contains("ORDER BY \"t0\".\"ZoneCode\" COLLATE \"C\" LIMIT", Golden("key_zone_list"), StringComparison.Ordinal);
        Assert.Contains("ORDER BY \"t0\".\"ZoneCode\" COLLATE \"C\" DESC LIMIT", Golden("key_zone_list_desc"), StringComparison.Ordinal);
    }
}
