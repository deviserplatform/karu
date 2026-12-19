using System.Globalization;
using Karu.Data.Dialect;
using Karu.Data.Records;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>Task 5.4 (design D8): a mapped entity whose key comes from <c>NEXT VALUE FOR</c> a sequence.</summary>
public class MappedSequenceTests
{
    private static readonly SqlServerWriteBuilder Builder = new();
    private static readonly SqlServerValueConverter Conv = new();

    private static EntityDef Things(string? schema, string? sequence) => new("sales", "Thing",
        [
            ExistingDbModels.F("Thing", "companyName", FieldType.String, "CompanyName", max: 40),
            ExistingDbModels.F("Thing", "orderDate", FieldType.DateTime, "OrderDate", physical: "datetime2(3)"),
        ],
        storage: ExistingDbModels.Storage(SoftDeleteDef.None, key: KeyGeneration.Sequence, sequence: sequence, schema: schema),
        table: "Things", id: FieldDef.ForMappedId("ThingID"));

    private static string Render(object? value) => value switch
    {
        null => "NULL",
        SqlServerDateTimeParameter p => $"{p.Value:yyyy-MM-dd HH:mm:ss} ({p.DbType})",
        _ => $"{Convert.ToString(value, CultureInfo.InvariantCulture)} ({value.GetType().Name})",
    };

    private static IReadOnlyDictionary<string, object?> Row(EntityDef entity) => new Dictionary<string, object?>
    {
        ["companyName"] = "Acme",
        ["orderDate"] = Conv.ToDb(entity.Field("orderDate")!, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc)),
    };

    /// <summary>Scenario "Sequence golden SQL".</summary>
    [Fact]
    public void Sequence_golden_sql()
    {
        var entity = Things("Sales", "things_seq");
        var sql = Builder.Insert(entity, Row(entity));
        var actual = $"-- insert_sequence\n{sql.Sql}\n\n-- parameters\n" + string.Concat(sql.Parameters.Select(p => $"@{p.Key} = {Render(p.Value)}\n"));
        AssertGolden("mapped_write_insert_sequence.sqlserver.sql", actual);
        Assert.StartsWith("DECLARE @seq_key bigint = NEXT VALUE FOR [Sales].[things_seq]; ", sql.Sql);
        Assert.Contains("(\"ThingID\", \"CompanyName\", \"OrderDate\") OUTPUT INSERTED.\"ThingID\" INTO @k VALUES (@seq_key, @p0, @p1)", sql.Sql);
        Assert.False(sql.Parameters.ContainsKey("seq"));
        Assert.DoesNotContain("COLLATE", sql.Sql);
    }

    [Fact]
    public void Names_are_bracket_quoted_per_part_and_a_bracket_is_doubled()
    {
        var entity = Things("Sales", "a]b");
        Assert.StartsWith("DECLARE @seq_key bigint = NEXT VALUE FOR [Sales].[a]]b]; ", Builder.Insert(entity, Row(entity)).Sql);
        var plain = Things(null, "things_seq");
        Assert.StartsWith("DECLARE @seq_key bigint = NEXT VALUE FOR [things_seq]; ", Builder.Insert(plain, Row(plain)).Sql);
        // Hostile text stays inside the brackets.
        var hostile = Things("Sales", "x]; SELECT 1; --");
        Assert.StartsWith("DECLARE @seq_key bigint = NEXT VALUE FOR [Sales].[x]]; SELECT 1; --]; ", Builder.Insert(hostile, Row(hostile)).Sql);
    }

    [Fact]
    public void A_sequence_key_without_a_name_is_refused_and_an_unkeyed_insert_is_unchanged()
    {
        var entity = Things("Sales", null);
        Assert.Throws<InvalidOperationException>(() => Builder.Insert(entity, Row(entity)));
        var none = new EntityDef("sales", "Thing", [ExistingDbModels.F("Thing", "companyName", FieldType.String, "CompanyName", max: 40)],
            storage: ExistingDbModels.Storage(SoftDeleteDef.None, key: KeyGeneration.None), table: "Things", id: FieldDef.ForMappedId("ThingID"));
        Assert.Throws<NotSupportedException>(() => Builder.Insert(none, new Dictionary<string, object?> { ["companyName"] = "x" }));
    }

    /// <summary>Scenario "Insert with a sequence key" on <c>seq_items</c> and <c>stock_seq</c> (starts at 100).</summary>
    [SqlServerFact]
    public void Insert_with_a_sequence_key()
    {
        using var db = ExistingDbModels.ExtrasDb();
        var item = new EntityDef("legacy", "SeqItem", [ExistingDbModels.F("SeqItem", "label", FieldType.String, "label", required: true, max: 20)],
            storage: ExistingDbModels.Storage(SoftDeleteDef.None, key: KeyGeneration.Sequence, sequence: "stock_seq"),
            table: "seq_items", id: FieldDef.ForMappedId("item_id", "int"));
        var service = new RecordService(db.Provider, ExistingDbModels.Model(item));

        var first = service.Create(item, ExistingDbModels.Body(new { label = "first" }));
        Assert.True(first.IsValid, ExistingDbModels.Errors(first.Errors));
        Assert.Equal(100L, first.Record!["id"]);
        var second = service.Create(item, ExistingDbModels.Body(new { label = "second" }));
        Assert.Equal(101L, second.Record!["id"]);

        using var c = db.Open();
        Assert.Equal(1, ExistingDbModels.Count(c, "SELECT COUNT(*) FROM seq_items WHERE item_id = 100 AND label = 'first'"));
        Assert.Equal(2, ExistingDbModels.Count(c, "SELECT COUNT(*) FROM seq_items"));
        Assert.Equal("second", service.Get(item, 101)!["label"]);
    }

    /// <summary>The sequence of a mapped test table, created by its DDL itself, also feeds the column default.</summary>
    [SqlServerFact]
    public void The_sequence_of_a_mapped_test_table_created_by_its_ddl_is_used()
    {
        using var db = new TestDb();
        var entity = new EntityDef("legacy", "Tag", [ExistingDbModels.F("Tag", "name", FieldType.String, "name", required: true, max: 30)],
            storage: ExistingDbModels.Storage(SoftDeleteDef.None, key: KeyGeneration.Sequence, sequence: "tag_seq"), table: "tags",
            id: FieldDef.ForMappedId("tag_id"));
        using (var c = db.Open())
            foreach (var operation in Karu.Data.Schema.SchemaOperation.ForNewEntity(entity)) Exec(c, db.Provider.Ddl.Render(operation));
        var service = new RecordService(db.Provider, ExistingDbModels.Model(entity));
        var first = service.Create(entity, ExistingDbModels.Body(new { name = "a" }));
        var second = service.Create(entity, ExistingDbModels.Body(new { name = "b" }));
        Assert.Equal([1L, 2L], new[] { first.Record!["id"], second.Record!["id"] });
        using var d = db.Open();
        Exec(d, "INSERT INTO tags (name) VALUES (N'c')");
        Assert.Equal(3, ExistingDbModels.Count(d, "SELECT tag_id FROM tags WHERE name = N'c'"));
    }
}
