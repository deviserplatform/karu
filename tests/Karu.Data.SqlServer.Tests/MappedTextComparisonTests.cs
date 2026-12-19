using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>Task 5.7 (design D9, ADR-0048): the case-insensitive and trailing-space behaviour of text columns that Karu does not
/// collate (the extras fixture's <c>cities</c>, <c>SQL_Latin1_General_CP1_CI_AS</c>). The database compares; Karu's own in-memory
/// comparison stays ordinal. These behaviours are documented, not prevented.</summary>
public class MappedTextComparisonTests
{
    private static readonly EntityDef City = new("legacy", "City",
        [ExistingDbModels.F("City", "name", FieldType.String, "name", required: true, unique: true, max: 40)],
        storage: ExistingDbModels.Storage(SoftDeleteDef.None, key: KeyGeneration.None), table: "cities",
        id: new FieldDef("id", FieldType.Id, "code", new Label("id", "Id"), required: true, unique: true, max: 10,
            physicalType: "varchar(10)", mapped: true, keyType: KeyType.String));

    private static (TestDb Db, RecordService Service) Setup(params (string Code, string Name)[] rows)
    {
        var db = ExistingDbModels.ExtrasDb();
        try
        {
            using var c = db.Open();
            foreach (var (code, name) in rows) Exec(c, $"INSERT INTO cities (code, name) VALUES ('{code}', '{name}')");
            return (db, new RecordService(db.Provider, ExistingDbModels.Model(City)));
        }
        catch { db.Dispose(); throw; }
    }

    private static QueryDef Query() => new("CityList", "legacy", City.QualifiedName, ["id", "name"], null, [new OrderDef("id")]);

    private static IEnumerable<string> Ids(QueryResult result) => result.Items.Select(r => (string)r["id"]!);

    /// <summary>Scenario "Case-insensitive column in a list filter".</summary>
    [SqlServerFact]
    public void Case_insensitive_column_in_a_list_filter()
    {
        var (db, service) = Setup(("BER", "Berlin"), ("PAR", "Paris"));
        using (db)
        {
            using var open = db.Open();
            var collation = Scalar(open, "SELECT collation_name FROM sys.columns WHERE object_id = OBJECT_ID(N'cities') AND name = 'name'");
            Assert.Equal("SQL_Latin1_General_CP1_CI_AS", collation);
            foreach (var filter in new[] { "name:eq:berlin", "name:eq:BERLIN", "name:eq:Berlin" })
            {
                var result = service.Query(Query(), new ListRequest { Filters = [filter], AllowedFilters = ["name"] });
                Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => $"{e.Field}:{e.Code}")));
                Assert.Equal(["BER"], Ids(result));
            }
            var ne = service.Query(Query(), new ListRequest { Filters = ["name:ne:berlin"], AllowedFilters = ["name"] });
            Assert.Equal(["PAR"], Ids(ne));
        }
    }

    /// <summary>Scenario "Unique check on a case-insensitive column".</summary>
    [SqlServerFact]
    public void Unique_check_on_a_case_insensitive_column()
    {
        var (db, service) = Setup(("CHA", "Chai"));
        using (db)
        {
            var clash = service.Create(City, ExistingDbModels.Body(new { id = "CH2", name = "chai" }));
            var error = Assert.Single(clash.Errors);
            Assert.Equal(("name", "unique"), (error.Field, error.Code));
            using var open = db.Open();
            Assert.Equal(1, ExistingDbModels.Count(open, "SELECT COUNT(*) FROM cities"));
            Assert.True(service.Create(City, ExistingDbModels.Body(new { id = "CH3", name = "Chang" })).IsValid);
        }
    }

    /// <summary>Scenario "Key lookup on a case-insensitive SQL Server column": the key read comes back as stored.</summary>
    [SqlServerFact]
    public void Key_lookup_on_a_case_insensitive_column()
    {
        var (db, service) = Setup(("NA-EAST", "North America East"));
        using (db)
        {
            var record = service.Get(City, RecordKey.Of("na-east"));
            Assert.NotNull(record);
            Assert.Equal("NA-EAST", record!["id"]);
            Assert.Equal("North America East", record["name"]);
        }
    }

    [SqlServerFact]
    public void A_trailing_space_is_a_duplicate()
    {
        var (db, service) = Setup(("BER", "Berlin"));
        using (db)
        {
            var padded = service.Create(City, ExistingDbModels.Body(new { id = "BE2", name = "Berlin " }));
            var error = Assert.Single(padded.Errors);
            Assert.Equal(("name", "unique"), (error.Field, error.Code));
            // The database itself says the same (the unique constraint ignores trailing spaces).
            using var c = db.Open();
            Assert.ThrowsAny<System.Data.Common.DbException>(() => Exec(c, "INSERT INTO cities (code, name) VALUES ('BE3', 'Berlin ')"));
            // A key with a trailing space finds the row too.
            Assert.Equal("BER", service.Get(City, RecordKey.Of("BER  "))?["id"]);
        }
    }

    /// <summary>ADR-0048 point 1: Karu's own comparison of a loaded record is ordinal, so it disagrees with the database.</summary>
    [SqlServerFact]
    public void The_in_memory_condition_does_not_match_a_different_case()
    {
        var (db, service) = Setup(("BER", "Berlin"));
        using (db)
        {
            var record = service.Get(City, RecordKey.Of("BER"))!;
            var eq = new CondCompare("name", CondOp.Eq, "berlin");
            Assert.False(ConditionEvaluator.Holds(eq, path => record[path]));
            Assert.True(ConditionEvaluator.Holds(new CondCompare("name", CondOp.Eq, "Berlin"), path => record[path]));
            // The database would match the same text.
            var result = service.Query(Query(), new ListRequest { Filters = ["name:eq:berlin"], AllowedFilters = ["name"] });
            Assert.Equal(["BER"], Ids(result));
        }
    }
}
