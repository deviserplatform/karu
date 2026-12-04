using System.Text;
using Karu.Data.Platform;
using Karu.Data.Query;
using Karu.Metamodel;
using static Karu.Data.Sqlite.Tests.MappedReadModelG5;

namespace Karu.Data.Sqlite.Tests;

/// <summary>add-storage-mapping 5.2: golden SQL of mapped reads (sqlite): list, get, join, lookup, count, the three
/// live conditions, a schema-qualified table and the pending-approval EXISTS.</summary>
public class MappedGoldenSqlTests
{
    public static TheoryData<string> Cases() => new("mapped_category_list_none", "mapped_product_list_flag", "mapped_product_get_flag",
        "mapped_order_list_timestamp", "mapped_order_join_query", "mapped_customer_lookup", "mapped_item_list_schema",
        "mapped_product_sales_list", "mapped_approval_pending");

    private static string Compile(string name)
    {
        var compiler = new Karu.Data.SqlKata.SqlKataQueryCompiler(Karu.Data.SqlKata.KataDialect.Sqlite);
        var values = new Karu.Data.Sqlite.SqliteValueConverter();
        var model = MappedReadModelG5.Model("sqlite");
        if (name == "mapped_approval_pending")
        {
            var pending = new ApprovalPendingQuery(7, ["Approver"], [Product, Order, Category, Item], 1, 20);
            return $"-- data\n{compiler.Compile(pending).Sql}\n\n-- count\n{compiler.Compile(pending with { Count = true }).Sql}\n";
        }
        var query = name switch
        {
            "mapped_category_list_none" => QueryResolver.ListQuery(model, Category, new ListRequest()).Query!,
            "mapped_product_list_flag" => QueryResolver.ListQuery(model, Product, new ListRequest(Sort: "name")).Query!,
            "mapped_product_get_flag" => QueryResolver.ById(model, Product, 5),
            "mapped_order_list_timestamp" => QueryResolver.ListQuery(model, Order, new ListRequest("2", "10", "customer", "desc")).Query!,
            "mapped_order_join_query" => QueryResolver.NamedQuery(model, model.FindQuery("sales", "OrdersByCustomer")!, new ListRequest(), values).Query!,
            "mapped_customer_lookup" => QueryResolver.Lookup(model, Customer, "ac_m", "10").Query!,
            "mapped_item_list_schema" => QueryResolver.ListQuery(model, Item, new ListRequest(Sort: "slot")).Query!,
            "mapped_product_sales_list" => QueryResolver.ListQuery(model, ProductSales, new ListRequest()).Query!,
            _ => throw new ArgumentException(name),
        };
        var compiled = compiler.Compile(query);
        return $"-- data\n{compiled.Data.Sql}\n\n-- count\n{compiled.Count.Sql}\n";
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Compiled_sql_matches_golden(string name)
    {
        var actual = Compile(name);
        var path = Path.Combine(TestSupport.GoldenDir, name + ".sqlite.sql");
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1") File.WriteAllText(path, actual, new UTF8Encoding(false));
        Assert.True(File.Exists(path), $"Missing golden file {path}; run with KARU_UPDATE_GOLDEN=1 to create it.");
        var expected = File.ReadAllText(path);
        Assert.True(expected == actual, $"Golden differs for {name}.{Environment.NewLine}--- expected{Environment.NewLine}{expected}{Environment.NewLine}--- actual{Environment.NewLine}{actual}");
    }
}
