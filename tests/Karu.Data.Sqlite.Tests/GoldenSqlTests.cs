using System.Text;
using Karu.Data.Query;
using Karu.Data.SqlKata;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

public class GoldenSqlTests
{
    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var query in new[] { "product_list_default", "product_list_paged_sorted", "product_list_sort_by_reference", "product_join_query", "brand_lookup" })
            foreach (var (suffix, dialect) in new[] { ("sqlite", "Sqlite"), ("postgresql", "PostgreSql"), ("sqlserver", "SqlServer") })
                data.Add($"{query}.{suffix}", dialect);
        return data;
    }

    private static ResolvedQuery Resolve(string name)
    {
        var model = Catalogue();
        return name.Split('.')[0] switch
        {
            "product_list_default" => QueryResolver.ListQuery(Product(), new ListRequest()).Query!,
            "product_list_paged_sorted" => QueryResolver.ListQuery(Product(), new ListRequest("2", "20", "name", "desc")).Query!,
            "product_list_sort_by_reference" => QueryResolver.ListQuery(
                model, model.FindEntity("Catalogue.Product")!, new ListRequest(Sort: "brand", Dir: "desc")).Query!,
            "product_join_query" => QueryResolver.NamedQuery(
                model, model.FindQuery("catalogue", "JoinGolden")!, new ListRequest("2", "10"), new SqliteValueConverter()).Query!,
            "brand_lookup" => QueryResolver.Lookup(model.FindEntity("Catalogue.Brand")!, "lu_m%", "10").Query!,
            var other => throw new ArgumentException(other),
        };
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Compiled_sql_matches_golden(string name, string dialectName)
    {
        var compiled = new SqlKataQueryCompiler(Enum.Parse<KataDialect>(dialectName)).Compile(Resolve(name));
        var actual = $"-- data\n{compiled.Data}\n\n-- count\n{compiled.Count}\n";
        var path = Path.Combine(GoldenDir, name + ".sql");
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1")
        {
            File.WriteAllText(path, actual, new UTF8Encoding(false));
            return;
        }
        Assert.True(File.Exists(path), $"Missing golden file {path}; run with KARU_UPDATE_GOLDEN=1 to create it.");
        var expected = File.ReadAllText(path);
        Assert.True(expected == actual, $"Golden SQL differs for {name}.{Environment.NewLine}--- expected ({path}){Environment.NewLine}{expected}{Environment.NewLine}--- actual{Environment.NewLine}{actual}");
    }
}
