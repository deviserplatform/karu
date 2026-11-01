using System.Globalization;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Metamodel;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

/// <summary>
/// Golden SQL of the command and delete writes (design D7, D9): the guarded transition UPDATE, the soft delete, and the
/// Matching query. Identifiers come from the metamodel and every value is a parameter. The PostgreSQL project pins the
/// same cases; update_product.sqlite.sql (no guard) stays as it is.
/// </summary>
public class CommandWriteGoldenSqlTests
{
    private static readonly DateTime DeletedAt = new(2026, 10, 31, 9, 15, 30, 123, DateTimeKind.Utc);

    /// <summary>Values that must never appear in SQL text.</summary>
    private static readonly string[] Literals = ["Active", "Draft", "Lum", "lum", "2026", "15:30"];

    private static EntityDef Product() => Catalogue().FindEntity("Catalogue.Product")!;

    private static CompiledSql Transition()
    {
        var product = Product();
        var values = new SqliteValueConverter();
        var status = product.Field("status")!;
        var set = new Dictionary<string, object?> { ["status"] = values.ToDb(status, "Active") };
        return new SqliteWriteBuilder().Update(product, 7, set, new UpdateGuard("status", [values.ToDb(status, "Draft")]));
    }

    private static CompiledSql SoftDelete()
    {
        var product = Product();
        return new SqliteWriteBuilder().SoftDelete(product, 7, new SqliteValueConverter().ToDb(product.DeletedAt, DeletedAt)!);
    }

    private static CompiledQuery Matching()
    {
        var model = Catalogue();
        var condition = new CondAll(
        [
            new CondCompare("status", CondOp.In, new[] { "Draft", "Active" }),
            new CondCompare("brand.name", CondOp.StartsWith, "Lum"),
        ]);
        var query = QueryResolver.Matching(model, model.FindEntity("Catalogue.Product")!, [7, 8, 9], condition, new SqliteValueConverter());
        return new Karu.Data.SqlKata.SqlKataQueryCompiler(Karu.Data.SqlKata.KataDialect.Sqlite).Compile(query);
    }

    private static string Write(string title, CompiledSql sql) =>
        $"-- {title}\n{sql.Sql}\n\n-- parameters\n" + string.Concat(sql.Parameters.Select(p => $"@{p.Key} = {Render(p.Value)}\n"));

    [Fact]
    public void Transition_product_matches_golden() =>
        AssertGolden("transition_product.sqlite.sql", Write("transition", Transition()));

    [Fact]
    public void Soft_delete_product_matches_golden() =>
        AssertGolden("soft_delete_product.sqlite.sql", Write("soft delete", SoftDelete()));

    [Fact]
    public void Matching_product_matches_golden()
    {
        var q = Matching();
        AssertGolden("matching_product.sqlite.sql", $"-- data\n{q.Data}\n\n-- count\n{q.Count}\n");
    }

    [Fact]
    public void No_value_appears_in_the_sql_text()
    {
        var q = Matching();
        foreach (var sql in new[] { Transition().Sql, SoftDelete().Sql, q.Data.Sql, q.Count.Sql })
            foreach (var literal in Literals)
                Assert.DoesNotContain(literal, sql, StringComparison.Ordinal);
    }

    [Fact]
    public void The_guard_only_appends_to_the_unguarded_update()
    {
        var product = Product();
        var set = new Dictionary<string, object?> { ["status"] = "Active" };
        var builder = new SqliteWriteBuilder();
        var plain = builder.Update(product, 7, set);
        Assert.Equal(plain.Sql, builder.Update(product, 7, set, null).Sql);
        var guarded = builder.Update(product, 7, set, new UpdateGuard("status", ["Draft", "Active"]));
        Assert.Equal(plain.Sql + " AND \"status\" IN (@g0, @g1)", guarded.Sql);
        Assert.Equal(["p0", "id", "g0", "g1"], guarded.Parameters.Keys);
    }

    [Fact]
    public void Guard_and_soft_delete_reject_bad_input()
    {
        var product = Product();
        var builder = new SqliteWriteBuilder();
        var set = new Dictionary<string, object?> { ["status"] = "Active" };
        Assert.Throws<ArgumentException>(() => builder.Update(product, 7, set, new UpdateGuard("status", [])));
        Assert.Throws<ArgumentException>(() => builder.Update(product, 7, set, new UpdateGuard("nope", ["Draft"])));
        Assert.Throws<ArgumentException>(() => builder.Update(product, 7, set, new UpdateGuard("deletedAt", ["x"])));
        Assert.Throws<ArgumentNullException>(() => builder.SoftDelete(product, 7, null!));
    }

    private static string Render(object? value) => value switch
    {
        null => "NULL",
        string s => $"{s} ({value.GetType().Name})",
        DateTimeOffset d => $"{d.ToString("O", CultureInfo.InvariantCulture)} ({value.GetType().Name})",
        DateTime d => $"{d.ToString("O", CultureInfo.InvariantCulture)} ({value.GetType().Name})",
        _ => $"{Convert.ToString(value, CultureInfo.InvariantCulture)} ({value.GetType().Name})",
    };

    private static void AssertGolden(string fileName, string actual)
    {
        var path = Path.Combine(GoldenDir, fileName);
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1")
            File.WriteAllText(path, actual, new System.Text.UTF8Encoding(false));
        Assert.True(File.Exists(path), $"Missing golden file {path}; run with KARU_UPDATE_GOLDEN=1 to create it.");
        var expected = File.ReadAllText(path);
        Assert.True(expected == actual, $"Golden SQL differs.{Environment.NewLine}--- expected ({path}){Environment.NewLine}{expected}{Environment.NewLine}--- actual{Environment.NewLine}{actual}");
    }
}
