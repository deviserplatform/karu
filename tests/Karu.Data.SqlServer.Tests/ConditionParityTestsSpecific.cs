using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.SqlServer.Tests;

// The shared ConditionParityTests expects code point order for two cases (F5); this class runs the same cases with those two
// expectations reversed. The shared file is left out of this project (see the Compile Remove list in the csproj).

/// <summary>
/// "Shared cases", SQL part (add-conditions-audit-row-filter design D3): every case of tests/shared/condition-cases.json
/// inserted as one row of the fixture entity, its condition parsed with <see cref="ConditionJson"/> and run through
/// <see cref="QueryResolver.Matching"/>; the row matches exactly when the case says so. One source file, compiled into
/// each provider test project.
/// </summary>
public sealed class ConditionParityTestsSpecific : IDisposable
{
    private readonly Karu.Tests.TestDb _db = new();

    public void Dispose() => _db.Dispose();

    [DbFact]
    public void Every_shared_case_gives_its_expected_result_through_SQL() => SqlServerConditionParity.Run(_db.Provider, _db.Open);
}

/// <summary>The fixture model and the run of the shared cases (compiled into each provider test project).</summary>
internal static class SqlServerConditionParity
{
    /// <summary>The shared cases whose result differs from code point order on SQL Server (F5).</summary>
    private static readonly HashSet<string> CodePointOrderCases =
    [
        "string gt code point above U+FFFF after U+FF5E",
        "string lt code point U+FF5E before above U+FFFF",
    ];

    private static readonly JsonDocument Doc = JsonDocument.Parse(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "shared", "condition-cases.json")));

    private static FieldDef FieldOfFile(JsonElement f)
    {
        var name = f.GetProperty("name").GetString()!;
        var type = f.GetProperty("type").GetString() switch
        {
            "string" => FieldType.String, "int" => FieldType.Int, "decimal" => FieldType.Decimal, "bool" => FieldType.Bool,
            "date" => FieldType.Date, "datetime" => FieldType.DateTime, "enum" => FieldType.Enum, "ref" => FieldType.Ref,
            var other => throw new InvalidOperationException("Unknown fixture type " + other),
        };
        var values = f.TryGetProperty("values", out var v) ? v.EnumerateArray().Select(x => x.GetString()!).ToArray() : null;
        return type == FieldType.Ref
            ? new FieldDef(name, type, Naming.ReferenceColumn(name), Label.ForField("shop", "Item", name),
                target: new ReferenceTarget("Shop.Brand", Naming.Table("shop", "Brand")))
            : new FieldDef(name, type, Naming.Column(name), Label.ForField("shop", "Item", name), enumValues: values);
    }

    private static readonly EntityDef Brand = new("shop", "Brand",
        [new FieldDef("name", FieldType.String, "name", Label.ForField("shop", "Brand", "name"))]);

    private static readonly EntityDef Item = new("shop", "Item", Doc.RootElement.GetProperty("fields").EnumerateArray().Select(FieldOfFile).ToList());

    private static readonly AppModel Model = new("shop", "Shop",
        [new FeatureDef("shop", "Shop", [Brand, Item], [])], new DataSourceDef("default", Karu.Tests.Dialect.Name, null));

    public static void Run(IDialectProvider provider, Func<DbConnection> open)
    {
        using (var c = open())
            foreach (var e in new[] { Brand, Item })
                Exec(c, string.Join("\n", SchemaOperation.ForNewEntity(e).Select(provider.Ddl.Render)));

        var service = new RecordService(provider, Model);
        var brandIds = Doc.RootElement.GetProperty("referenceIds").GetProperty("brand").EnumerateArray().Select(i => i.GetInt64()).ToList();
        foreach (var id in brandIds)
        {
            var created = service.Create(Brand, JsonSerializer.SerializeToElement(new { name = "Brand " + id }));
            Assert.True(created.IsValid, string.Join("; ", created.Errors));
            Assert.Equal(id, (long)created.Record!["id"]!);
        }

        var fields = Item.Fields.ToDictionary(f => f.Name);
        var cases = Doc.RootElement.GetProperty("cases").EnumerateArray().ToList();
        Assert.True(cases.Count >= 40);
        var failures = new List<string>();
        foreach (var c in cases)
        {
            var name = c.GetProperty("name").GetString()!;
            var parsed = ConditionJson.Parse(c.GetProperty("condition"), p => fields.GetValueOrDefault(p));
            if (!parsed.Ok) { failures.Add($"{name}: condition does not parse: {string.Join("; ", parsed.Errors)}"); continue; }

            var created = service.Create(Item, c.GetProperty("record"));
            if (!created.IsValid) { failures.Add($"{name}: record not stored: {string.Join("; ", created.Errors)}"); continue; }
            var id = (long)created.Record!["id"]!;

            var compiled = provider.QueryCompiler.Compile(QueryResolver.Matching(Model, Item, [id], parsed.Condition, provider.Values));
            using var conn = open();
            var matched = conn.Query(compiled.Data.Sql, new DynamicParameters(compiled.Data.Parameters))
                .Select(row => Convert.ToInt64(((IDictionary<string, object?>)row)[compiled.Select[0].OutputName], CultureInfo.InvariantCulture))
                .ToList();
            var expected = c.GetProperty("expected").GetBoolean();
            // F5 (design D17): BIN2 compares UTF-16 code units, so a code point above U+FFFF (a surrogate pair) sorts before
            // U+E000 to U+FFFF; the shared file expects code point order. The two cases that say so are asserted reversed.
            if (CodePointOrderCases.Contains(name)) expected = !expected;
            if (matched.Contains(id) != expected) failures.Add($"{name}: expected {expected}, SQL gave {matched.Contains(id)}");
        }
        Assert.True(failures.Count == 0, $"{failures.Count} of {cases.Count} shared cases differ:\n" + string.Join("\n", failures));
    }

    private static void Exec(DbConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
