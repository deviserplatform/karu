using System.Data.Common;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Model;

namespace Karu.Tests;

/// <summary>
/// add-storage-mapping 13.1 (spec "Legacy orders on both providers" and design D17): the legacy-orders sample model over
/// its fixture script on one provider. One copy, linked into the SQLite, PostgreSQL and SQL Server test projects; all assert
/// the same literal records and statuses, so a difference between the providers fails one of them.
/// </summary>
internal sealed class MappedBehaviourScenarios
{
    /// <param name="Provider">The provider the fixture is built on.</param>
    /// <param name="Open">Opens a connection to the database that holds the fixture.</param>
    /// <param name="FixtureFile">The fixture script of the provider (<c>sqlite.sql</c>, <c>postgresql.sql</c> or <c>sqlserver.sql</c>).</param>
    /// <param name="Edit">An optional edit of the script text before it runs.</param>
    /// <param name="StorageEdit">An optional edit of the text of <c>infra/storage/sales.yaml</c> (design D2): with it, the model is
    /// built from a temporary copy of the sample that holds the edited file, and the copy is deleted afterwards.</param>
    /// <param name="DataSourcesEdit">An optional edit of the text of <c>infra/datasources.yaml</c>, applied to the same copy (the
    /// sample declares no SQL Server data source).</param>
    public sealed record Db(IDialectProvider Provider, Func<DbConnection> Open, string FixtureFile, Func<string, string>? Edit = null,
        Func<string, string>? StorageEdit = null, Func<string, string>? DataSourcesEdit = null);

    static string Sample(string repoRoot) => Path.Combine(repoRoot, "samples", "legacy-orders");

    readonly Db db;
    readonly AppModel model;
    readonly RecordService records;

    public MappedBehaviourScenarios(Db db, string repoRoot)
    {
        this.db = db;
        model = BuildModel(Sample(repoRoot), db.StorageEdit, db.DataSourcesEdit);
        var script = File.ReadAllText(Path.Combine(Sample(repoRoot), "fixtures", db.FixtureFile));
        using (var c = db.Open())
            foreach (var batch in db.Provider.MigrationSession.Batches((db.Edit ?? (s => s))(script)))
                c.Execute(batch);
        records = new RecordService(db.Provider, model);
    }

    static AppModel BuildModel(string sample, Func<string, string>? storageEdit, Func<string, string>? dataSourcesEdit)
    {
        if (storageEdit is null && dataSourcesEdit is null) return Built(sample);
        var copy = Path.Combine(Path.GetTempPath(), "karu-mapped-behaviour-" + Guid.NewGuid().ToString("N"));
        try
        {
            CopyDirectory(sample, copy);
            EditFile(Path.Combine(copy, "infra", "storage", "sales.yaml"), storageEdit);
            EditFile(Path.Combine(copy, "infra", "datasources.yaml"), dataSourcesEdit);
            return Built(copy);
        }
        finally
        {
            if (Directory.Exists(copy)) Directory.Delete(copy, true);
        }
    }

    static void EditFile(string file, Func<string, string>? edit)
    {
        if (edit is not null) File.WriteAllText(file, edit(File.ReadAllText(file)));
    }

    static AppModel Built(string folder)
    {
        var built = MetamodelBuilder.Build(folder);
        return built.Model ?? throw new InvalidOperationException(string.Join("\n", built.Diagnostics));
    }

    static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDirectory(d, Path.Combine(to, Path.GetFileName(d)));
    }

    EntityDef E(string name) => model.Entities.Single(e => e.Name == name);

    static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    static string Dump(object? value) => JsonSerializer.Serialize(value);

    string Row(string entity, long id) => records.Get(E(entity), id) is { } r ? Dump(RecordJson.ToJson(E(entity), r)) : "missing";

    ListResult Page(string entity, string? sort = null, string? dir = null, string? size = null)
    {
        var result = records.List(E(entity), new ListRequest(Size: size, Sort: sort, Dir: dir));
        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => $"{e.Field}:{e.Code}")));
        return result;
    }

    string Dumped(string entity, ListResult result) =>
        Dump(result.Items.Select(r => RecordJson.ToJson(E(entity), r)).ToList());

    IEnumerable<string> Names(string entity, string field, ListResult result) =>
        result.Items.Select(r => RecordJson.ToJson(E(entity), r)[field]?.ToString() ?? "null");

    static long Created(CreateResult r)
    {
        Assert.True(r.IsValid, string.Join("; ", r.Errors.Select(e => $"{e.Field}:{e.Code}:{e.Message}")));
        return Convert.ToInt64(r.Record!["id"]);
    }

    /// <summary>Products with the flag set among those matching <paramref name="where"/>.</summary>
    int DeletedProducts(string where) =>
        Scalar<int>($"SELECT COUNT(*) FROM products WHERE is_deleted = {Dialect.BoolLiteral(true)} AND {where}");

    T Scalar<T>(string sql)
    {
        using var c = db.Open();
        return c.ExecuteScalar<T>(sql)!;
    }

    /// <summary>"Legacy orders on both providers": lists show live records only and widen the narrow key and integer
    /// columns; mixed-case table and column names resolve; a view lists with its computed column; decimals come back exact.</summary>
    public void Lists_and_gets_return_the_same_records()
    {
        var categories = Page("Category");
        Assert.Equal(3, categories.Total);
        Assert.Equal("""[{"id":1,"name":"Beverages","description":"Soft drinks, coffees, teas"},{"id":2,"name":"Condiments","description":"Sweet and savory sauces, relishes, spreads"},{"id":3,"name":"Produce","description":null}]""",
            Dumped("Category", categories));
        Assert.Equal(1L, Convert.ToInt64(categories.Items[0]["id"]));

        // Flag soft delete: the stocked-out product is not listed or fetched.
        var products = Page("Product");
        Assert.Equal(5, products.Total);
        Assert.Equal(["Chai", "Chang", "Aniseed Syrup", "Gumbo Mix", "Dried Pears"], Names("Product", "name", products));
        Assert.Equal("""{"id":1,"name":"Chai","category":{"id":1,"display":"Beverages"},"unitPrice":"18.00","discontinued":false}""", Row("Product", 1));
        Assert.Equal("""{"id":4,"name":"Gumbo Mix","category":{"id":2,"display":"Condiments"},"unitPrice":"21.35","discontinued":true}""", Row("Product", 4));
        Assert.Equal("missing", Row("Product", 6));

        // Timestamp soft delete: the cancelled order is not listed or fetched.
        var orders = Page("Order");
        Assert.Equal(3, orders.Total);
        Assert.Equal("missing", Row("Order", 4));
        Assert.Equal("""{"id":1,"customer":{"id":1,"display":"Alfreds Futterkiste"},"employee":{"id":1,"display":"Nancy"},"orderDate":"2024-03-01T09:30:00.000Z","shipCity":"Berlin","details":[{"product":{"id":1,"display":"Chai"},"quantity":2},{"product":{"id":2,"display":"Chang"},"quantity":1}]}""", Row("Order", 1));

        // Prices are exact on both providers (REAL on SQLite is rounded to the declared scale).
        var cents = products.Items.Sum(p => Math.Round(Convert.ToDecimal(p["unitPrice"]) * 100));
        Assert.Equal(9885m, cents);

        Assert.Equal("""{"id":1,"firstName":"Nancy","lastName":"Davolio","hiredOn":"2020-05-01"}""", Row("Employee", 1));
        Assert.Equal("""{"id":2,"companyName":"Ana Trujillo Emparedados","contactName":"Ana Trujillo","place":{"city":"Mexico City","country":"Mexico"},"customerCode":"ANATR"}""", Row("Customer", 2));

        // The view lists one row per product, cancelled orders excluded from the sums; a view is read by its key.
        var sales = Page("ProductSales");
        Assert.Equal(6, sales.Total);
        Assert.Equal("""{"id":1,"name":"Chai","unitsSold":5}""", Row("ProductSales", 1));
        Assert.Equal("""{"id":2,"name":"Chang","unitsSold":1}""", Row("ProductSales", 2));
        Assert.Equal("""{"id":6,"name":"Old Stock Tea","unitsSold":0}""", Row("ProductSales", 6));
        Assert.Equal("missing", Row("ProductSales", 99));
    }

    /// <summary>Sorts: text in the column's collation (<c>COLLATE "C"</c> on PostgreSQL equals SQLite's binary order),
    /// nullable <c>shipCity</c> with NULLs first ascending and last descending, and a sort on a mapped integer.</summary>
    public void Sorts_agree_on_text_and_nulls()
    {
        Assert.Equal(["Alfreds Futterkiste", "Ana Trujillo Emparedados", "Around the Horn", "Berglunds snabbkop"],
            Names("Customer", "companyName", Page("Customer", "companyName")));
        Assert.Equal(["Berglunds snabbkop", "Around the Horn", "Ana Trujillo Emparedados", "Alfreds Futterkiste"],
            Names("Customer", "companyName", Page("Customer", "companyName", "desc")));

        // Two orders without a ship city.
        Created(records.Create(E("Order"), Json(new { customer = 1, orderDate = "2024-04-01T08:00:00Z" })));
        Created(records.Create(E("Order"), Json(new { customer = 2, orderDate = "2024-04-02T08:00:00Z", shipCity = "Aachen" })));
        Created(records.Create(E("Order"), Json(new { customer = 3, orderDate = "2024-04-03T08:00:00Z" })));
        Assert.Equal(["null", "null", "Aachen", "Berlin", "London", "Mexico City"], Names("Order", "shipCity", Page("Order", "shipCity")));
        Assert.Equal(["Mexico City", "London", "Berlin", "Aachen", "null", "null"], Names("Order", "shipCity", Page("Order", "shipCity", "desc")));

        Assert.Equal(["Dried Pears", "Gumbo Mix", "Chang", "Chai", "Aniseed Syrup"], Names("Product", "name", Page("Product", "unitPrice", "desc")));
        Assert.Equal(["5", "4", "3", "2", "1"], Names("Product", "id", Page("Product", "id", "desc")));
    }

    /// <summary>"Join to a mapped target" and filters: a named query reads through the references of mapped entities, filters
    /// compile with the mapped column and live conditions, and a lookup lists live records only.</summary>
    public void Queries_join_and_filter_over_mapped_tables()
    {
        var query = new QueryDef("OrderList", "sales", "Sales.Order", ["id", "customer.companyName", "employee.lastName", "shipCity"], null,
            [new OrderDef("id")]);
        var result = records.Query(query, new ListRequest());
        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => $"{e.Field}:{e.Code}")));
        Assert.Equal(3, result.Total);
        Assert.Equal("""[{"id":1,"customer.companyName":"Alfreds Futterkiste","employee.lastName":"Davolio","shipCity":"Berlin"},{"id":2,"customer.companyName":"Ana Trujillo Emparedados","employee.lastName":"Fuller","shipCity":"Mexico City"},{"id":3,"customer.companyName":"Around the Horn","employee.lastName":"Davolio","shipCity":"London"}]""",
            Dump(result.Items.Select(RecordJson.ToJson).ToList()));

        var filtered = records.Query(query, new ListRequest { Filters = ["shipCity:eq:London"], AllowedFilters = ["shipCity"] });
        Assert.True(filtered.IsValid, string.Join("; ", filtered.Errors.Select(e => $"{e.Field}:{e.Code}")));
        Assert.Equal([3L], filtered.Items.Select(r => Convert.ToInt64(r["id"])));

        // Items join to a soft-deleted product (the target is still joined, it is only hidden from the product's own list).
        var items = new QueryDef("Items", "sales", "Sales.OrderItem", ["id", "order.id", "product.name", "quantity"], null, [new OrderDef("id")]);
        var itemRows = records.Query(items, new ListRequest(Size: "100"));
        Assert.True(itemRows.IsValid, string.Join("; ", itemRows.Errors.Select(e => $"{e.Field}:{e.Code}")));
        Assert.Equal(8, itemRows.Total);
        Assert.Equal(1L, Convert.ToInt64(itemRows.Items[0]["id"]));

        var lookup = records.Lookup(E("Product"), null, null);
        Assert.Equal(5, lookup.Total);
        Assert.DoesNotContain(lookup.Items, i => i.Id == 6);
        Assert.Equal([2L], records.Lookup(E("Customer"), "Ana", null).Items.Select(i => i.Id));
    }

    /// <summary>"Create", "update" and the key rules: the database generates the key; the stored row has the mapped
    /// columns; a value object spreads over its columns; a timestamp reads back as the same UTC instant.</summary>
    public void Create_and_update_store_the_mapped_columns()
    {
        var customer = Created(records.Create(E("Customer"), Json(new { companyName = "Blauer See", place = new { city = "Hamburg", country = "Germany" } })));
        Assert.Equal(5, customer);
        Assert.Equal("""{"id":5,"companyName":"Blauer See","contactName":null,"place":{"city":"Hamburg","country":"Germany"},"customerCode":null}""", Row("Customer", customer));
        Assert.Equal("Hamburg", Scalar<string>("""SELECT "City" FROM "Customers" WHERE "CustomerID" = 5"""));
        // The column the model ignores keeps its database default.
        Assert.Equal(1, Scalar<int>("""SELECT "RowVersion" FROM "Customers" WHERE "CustomerID" = 5"""));

        var updated = records.Update(E("Customer"), customer, Json(new { companyName = "Blauer See GmbH", contactName = "Frieda", place = new { city = "Hamburg", country = "Germany" } }));
        Assert.True(updated.IsValid, string.Join("; ", updated.Errors));
        Assert.Equal("""{"id":5,"companyName":"Blauer See GmbH","contactName":"Frieda","place":{"city":"Hamburg","country":"Germany"},"customerCode":null}""", Row("Customer", customer));

        // timestamp (no zone): the UTC instant sent is the instant read back, on both providers.
        var order = Created(records.Create(E("Order"), Json(new { customer, orderDate = "2024-07-01T23:15:30Z", shipCity = "Hamburg" })));
        Assert.Equal(5, order);
        Assert.Equal("""{"id":5,"customer":{"id":5,"display":"Blauer See GmbH"},"employee":null,"orderDate":"2024-07-01T23:15:30.000Z","shipCity":"Hamburg","details":[]}""", Row("Order", order));

        var product = Created(records.Create(E("Product"), Json(new { name = "Tofu", category = 3, unitPrice = "23.25", discontinued = false })));
        Assert.Equal(7, product);
        Assert.Equal("""{"id":7,"name":"Tofu","category":{"id":3,"display":"Produce"},"unitPrice":"23.25","discontinued":false}""", Row("Product", product));
        Assert.Equal(0, DeletedProducts("product_id = 7"));

        // A unique field of a mapped entity is checked before the write.
        var duplicate = records.Create(E("Category"), Json(new { name = "Produce" }));
        Assert.Equal(("name", "unique"), (Assert.Single(duplicate.Errors).Field, Assert.Single(duplicate.Errors).Code));
        var category = Created(records.Create(E("Category"), Json(new { name = "Dairy" })));
        Assert.Equal(4, category);
        Assert.Equal(4L, Convert.ToInt64(records.Get(E("Category"), 4)!["id"]));
    }

    /// <summary>"Range check": a reference to a smallint key outside the declared width is refused with 422 <c>outOfRange</c>
    /// before the write, the same on both providers; a key that fits is read back widened.</summary>
    public void Values_outside_the_declared_width_are_refused()
    {
        var tooBig = records.Create(E("Product"), Json(new { name = "Tofu", category = 40000, unitPrice = "1.00", discontinued = false }));
        var error = Assert.Single(tooBig.Errors);
        Assert.Equal(("category", "outOfRange"), (error.Field, error.Code));
        Assert.Equal(6, Scalar<int>("SELECT COUNT(*) FROM products"));

        var fits = Created(records.Create(E("Product"), Json(new { name = "Tofu", category = 3, unitPrice = "1.00", discontinued = false })));
        Assert.Equal(7, fits);
        Assert.IsType<long>(records.Get(E("Category"), 3)!["id"]);
    }

    /// <summary>"Read-only employee", "Delete a customer", "Flag delete", "Timestamp delete", "Hard delete": each delete
    /// strategy gives the same status and leaves the same rows on both providers.</summary>
    public void Every_delete_strategy_gives_the_same_result()
    {
        // Delete disabled (Category, Customer) and read-only (Employee, ProductSales): nothing is written.
        Assert.Equal(DeleteStatus.Disabled, records.Delete(E("Customer"), 1).Status);
        Assert.Equal(DeleteStatus.Disabled, records.Delete(E("Category"), 1).Status);
        Assert.Equal(DeleteStatus.Disabled, records.Delete(E("Employee"), 1).Status);
        Assert.Equal(4, Scalar<int>("""SELECT COUNT(*) FROM "Customers" """));
        Assert.Equal(3, Scalar<int>("SELECT COUNT(*) FROM employees"));

        // Referenced rows are refused (the foreign key's live referencers), the same on both providers.
        Assert.Equal(DeleteStatus.Referenced, records.Delete(E("Product"), 5).Status);
        Assert.Equal(DeleteStatus.Referenced, records.Delete(E("Order"), 2).Status);

        // Flag: the row stays, its flag is set, and it leaves every read; a second delete finds nothing.
        var tofu = Created(records.Create(E("Product"), Json(new { name = "Tofu", unitPrice = "23.25", discontinued = false })));
        Assert.Equal(DeleteStatus.Deleted, records.Delete(E("Product"), tofu).Status);
        Assert.Equal(7, Scalar<int>("SELECT COUNT(*) FROM products"));
        Assert.Equal(2, DeletedProducts("1 = 1"));
        Assert.Equal("missing", Row("Product", tofu));
        Assert.Equal(5, Page("Product").Total);
        Assert.Equal(DeleteStatus.Missing, records.Delete(E("Product"), tofu).Status);
        Assert.Equal(DeleteStatus.Missing, records.Delete(E("Product"), 6).Status);

        // Timestamp: CancelledAt is set to a time, the row stays.
        var order = Created(records.Create(E("Order"), Json(new { customer = 1, orderDate = "2024-05-01T10:00:00Z" })));
        Assert.Equal(DeleteStatus.Deleted, records.Delete(E("Order"), order).Status);
        Assert.Equal(5, Scalar<int>("""SELECT COUNT(*) FROM "Orders" """));
        Assert.Equal(2, Scalar<int>("""SELECT COUNT(*) FROM "Orders" WHERE "CancelledAt" IS NOT NULL"""));
        Assert.Equal("missing", Row("Order", order));
        Assert.Equal(3, Page("Order").Total);

        // Hard: the row is gone.
        Assert.Equal(DeleteStatus.Deleted, records.Delete(E("OrderItem"), 1).Status);
        Assert.Equal(7, Scalar<int>("SELECT COUNT(*) FROM order_items"));
        Assert.Equal("missing", Row("OrderItem", 1));
        Assert.Equal(DeleteStatus.Missing, records.Delete(E("OrderItem"), 1).Status);
    }

    /// <summary>D17 "Flag semantics": a product whose flag is NULL counts as live (<c>IS NOT TRUE</c> / <c>IS NOT 1</c>).
    /// Needs the fixture edited to make the column nullable (<see cref="Db.Edit"/>).</summary>
    public void A_null_flag_counts_as_live()
    {
        var tofu = Created(records.Create(E("Product"), Json(new { name = "Tofu", unitPrice = "23.25", discontinued = false })));
        using (var c = db.Open())
            c.Execute($"UPDATE products SET is_deleted = NULL WHERE product_id = {tofu}");
        Assert.Equal(6, Page("Product").Total);
        Assert.Contains("Tofu", Names("Product", "name", Page("Product")));
        Assert.NotEqual("missing", Row("Product", tofu));
        Assert.True(records.Update(E("Product"), tofu, Json(new { name = "Tofu 2", unitPrice = "23.25", discontinued = false })).IsValid);
        Assert.Equal(DeleteStatus.Deleted, records.Delete(E("Product"), tofu).Status);
        Assert.Equal(5, Page("Product").Total);
        Assert.Equal("missing", Row("Product", tofu));
    }

    /// <summary>"Padded code read on PostgreSQL": the stored <c>char(8)</c> value is padded by PostgreSQL (SQLite stores it\n    /// as written), and the field is read without padding in a get and a list.</summary>
    public void A_fixed_length_code_is_read_without_padding()
    {
        Assert.Equal(Dialect.StoredCustomerCodeBytes, Scalar<int>(Dialect.CustomerCodeBytesSql));
        Assert.Equal("""{"id":1,"companyName":"Alfreds Futterkiste","contactName":"Maria Anders","place":{"city":"Berlin","country":"Germany"},"customerCode":"ALFKI"}""", Row("Customer", 1));
        Assert.Equal(["ALFKI", "ANATR", "AROUT", "BERGS"], Names("Customer", "customerCode", Page("Customer", "customerCode")));
    }

    /// <summary>"Same value on both providers": a created code reads back, matches an equality filter and a contains filter, and
    /// sorts, with the same result on both providers.</summary>
    public void A_fixed_length_code_behaves_the_same_on_both_providers()
    {
        var customer = Created(records.Create(E("Customer"), Json(new { companyName = "Blauer See", customerCode = "BLAUS" })));
        Assert.Equal(5, customer);
        Assert.Equal("""{"id":5,"companyName":"Blauer See","contactName":null,"place":null,"customerCode":"BLAUS"}""", Row("Customer", customer));

        // Filters belong to named queries; the list page uses the same compiler.
        var query = new QueryDef("CustomerCodes", "sales", "Sales.Customer", ["id", "customerCode"], null, [new OrderDef("id")]);
        List<(long Id, string? Code)> Filtered(string filter)
        {
            var result = records.Query(query, new ListRequest { Filters = [filter], AllowedFilters = ["customerCode"] });
            Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => $"{e.Field}:{e.Code}")));
            return result.Items.Select(r => (Convert.ToInt64(r["id"]), RecordJson.ToJson(r)["customerCode"]?.ToString())).ToList();
        }

        Assert.Equal([(5L, "BLAUS")], Filtered("customerCode:eq:BLAUS"));
        Assert.Equal([(5L, "BLAUS")], Filtered("customerCode:contains:LAU"));
        Assert.Equal([(2L, "ANATR")], Filtered("customerCode:eq:ANATR"));
        Assert.Equal(["ALFKI", "ANATR", "AROUT", "BERGS", "BLAUS"], Names("Customer", "customerCode", Page("Customer", "customerCode")));
        Assert.Equal(["BLAUS", "BERGS", "AROUT", "ANATR", "ALFKI"], Names("Customer", "customerCode", Page("Customer", "customerCode", "desc")));
    }

    /// <summary>"Varying text keeps its spaces": a mapped <c>varchar(30)</c> column keeps the trailing spaces it stores.</summary>
    public void Varying_text_keeps_its_spaces()
    {
        using (var c = db.Open())
            c.Execute("""UPDATE "Customers" SET "City" = 'Berlin  ' WHERE "CustomerID" = 1""");
        Assert.Equal("""{"id":1,"companyName":"Alfreds Futterkiste","contactName":"Maria Anders","place":{"city":"Berlin  ","country":"Germany"},"customerCode":"ALFKI"}""", Row("Customer", 1));
    }

    const string SpeedyExpress = "0b9d2f4e-3c1a-4e7b-9a55-6c1f0d2a7b01";
    const string UnitedPackage = "5e8c7a12-94d3-4b6f-8f20-a3b1c4d5e602";
    const string FederalShipping = "c4a1e9d0-7b2f-4c38-b6e4-12f8a9d0c303";

    string RowOf(string entity, RecordKey key) => records.Get(E(entity), key) is { } r ? Dump(RecordJson.ToJson(E(entity), r)) : "missing";

    static string CreatedKey(CreateResult r)
    {
        Assert.True(r.IsValid, string.Join("; ", r.Errors.Select(e => $"{e.Field}:{e.Code}:{e.Message}")));
        return Assert.IsType<string>(r.Record!["id"]);
    }

    /// <summary>"Fixture with uuid and string keys", "String key with a slash and a comma", "Territory references a shipper":
    /// a list of text keys is in byte order (an uppercase key sorts before a lowercase one), a key with a slash, a comma,
    /// a plus or a percent sign is got by its text, and a territory shows the shipper it references.</summary>
    public void Territories_list_in_byte_order_and_get_by_their_text_key()
    {
        var territories = Page("Territory", "id");
        Assert.Equal(3, territories.Total);
        Assert.Equal(["A+B %", "EU/WEST,2", "NA-EAST"], Names("Territory", "id", territories));
        Assert.Equal(["NA-EAST", "EU/WEST,2", "A+B %"], Names("Territory", "id", Page("Territory", "id", "desc")));

        Created(records.Create(E("Territory"), Json(new { id = "a/1", description = "Lowercase key" })), expectKey: "a/1");
        Created(records.Create(E("Territory"), Json(new { id = "Z-9", description = "Last uppercase key" })), expectKey: "Z-9");
        Assert.Equal(["A+B %", "EU/WEST,2", "NA-EAST", "Z-9", "a/1"], Names("Territory", "id", Page("Territory", "id")));

        Assert.Equal($$$"""{"id":"EU/WEST,2","description":"Western Europe","shipper":{"id":"{{{SpeedyExpress}}}","display":"Speedy Express"}}""",
            RowOf("Territory", RecordKey.Of("EU/WEST,2")));
        Assert.Equal($$$"""{"id":"A\u002BB %","description":"Test territory with a plus and a percent sign","shipper":{"id":"{{{FederalShipping}}}","display":"Federal Shipping"}}""",
            RowOf("Territory", RecordKey.Of("A+B %")));
        Assert.Equal("missing", RowOf("Territory", RecordKey.Of("eu/west,2")));
    }

    static string Created(CreateResult r, string expectKey)
    {
        var key = CreatedKey(r);
        Assert.Equal(expectKey, key);
        return key;
    }

    /// <summary>"String key with a slash and a comma": create with an assigned key, a duplicate is refused, update changes
    /// the description and the shipper but not the key, and delete removes the row; a territory without a shipper is allowed.</summary>
    public void Territory_create_update_and_delete_by_an_assigned_text_key()
    {
        var key = RecordKey.Of("N/1,X");
        Created(records.Create(E("Territory"), Json(new { id = "N/1,X", description = "North one", shipper = UnitedPackage })), "N/1,X");
        Assert.Equal($$$"""{"id":"N/1,X","description":"North one","shipper":{"id":"{{{UnitedPackage}}}","display":"United Package"}}""", RowOf("Territory", key));
        Assert.Equal(4, Scalar<int>("SELECT COUNT(*) FROM territories"));
        Assert.Equal("N/1,X", Scalar<string>("""SELECT "TerritoryCode" FROM territories WHERE shipper_id = '""" + UnitedPackage + "' AND description = 'North one'"));

        var again = records.Create(E("Territory"), Json(new { id = "N/1,X", description = "Again" }));
        var error = Assert.Single(again.Errors);
        Assert.Equal(("id", "unique"), (error.Field, error.Code));
        Assert.Equal(4, Scalar<int>("SELECT COUNT(*) FROM territories"));

        var tooLong = records.Create(E("Territory"), Json(new { id = new string('x', 21), description = "Too long" }));
        Assert.Equal(("id", "maxLength"), (Assert.Single(tooLong.Errors).Field, Assert.Single(tooLong.Errors).Code));

        Assert.True(records.Update(E("Territory"), key, Json(new { description = "North one, renamed", shipper = SpeedyExpress })).IsValid);
        Assert.Equal($$$"""{"id":"N/1,X","description":"North one, renamed","shipper":{"id":"{{{SpeedyExpress}}}","display":"Speedy Express"}}""", RowOf("Territory", key));
        var otherKey = records.Update(E("Territory"), key, Json(new { id = "N/2,X", description = "x" }));
        Assert.Equal(("id", "readOnly"), (Assert.Single(otherKey.Errors).Field, Assert.Single(otherKey.Errors).Code));

        Assert.Equal(DeleteStatus.Deleted, records.Delete(E("Territory"), key).Status);
        Assert.Equal("missing", RowOf("Territory", key));
        Assert.Equal(3, Scalar<int>("SELECT COUNT(*) FROM territories"));
        Assert.Equal(DeleteStatus.Missing, records.Delete(E("Territory"), key).Status);
        Assert.Equal(DeleteStatus.Deleted, records.Delete(E("Territory"), RecordKey.Of("A+B %")).Status);
        Assert.Equal(2, Scalar<int>("SELECT COUNT(*) FROM territories"));
    }

    /// <summary>"Uuid key with a database default": the three shippers list in lowercase uuid order, a created shipper gets
    /// its key from the database default (a lowercase uuid), it can be updated, and a shipper a territory references is
    /// refused on delete while an unreferenced one is removed.</summary>
    /// <param name="sqlServerGuidOrder">True on SQL Server, where a <c>uniqueidentifier</c> sorts in its own byte order (the last six
    /// bytes first), so the shippers list as Federal Shipping, Speedy Express, United Package.</param>
    public void A_shipper_gets_a_generated_uuid_key(bool sqlServerGuidOrder = false)
    {
        var shippers = Page("Shipper", "id");
        Assert.Equal(3, shippers.Total);
        Assert.Equal(sqlServerGuidOrder ? [FederalShipping, SpeedyExpress, UnitedPackage] : [SpeedyExpress, UnitedPackage, FederalShipping],
            Names("Shipper", "id", shippers));
        Assert.Equal($$$"""{"id":"{{{UnitedPackage}}}","companyName":"United Package","phone":null}""", RowOf("Shipper", RecordKey.Of(Guid.Parse(UnitedPackage))));

        var created = CreatedKey(records.Create(E("Shipper"), Json(new { companyName = "Cargo Co", phone = "+31 20 555 0100" })));
        Assert.True(Guid.TryParse(created, out var guid));
        Assert.Equal(guid.ToString("D"), created);
        Assert.Equal(4, Scalar<int>("SELECT COUNT(*) FROM shippers"));
        var key = RecordKey.Of(guid);
        Assert.Equal($$$"""{"id":"{{{created}}}","companyName":"Cargo Co","phone":"\u002B31 20 555 0100"}""", RowOf("Shipper", key));

        var sent = records.Create(E("Shipper"), Json(new { id = Guid.NewGuid().ToString("D"), companyName = "Mine" }));
        Assert.Equal(("id", "readOnly"), (Assert.Single(sent.Errors).Field, Assert.Single(sent.Errors).Code));

        Assert.True(records.Update(E("Shipper"), key, Json(new { companyName = "Cargo Company", phone = (string?)null })).IsValid);
        Assert.Equal($$$"""{"id":"{{{created}}}","companyName":"Cargo Company","phone":null}""", RowOf("Shipper", key));

        Assert.Equal(DeleteStatus.Referenced, records.Delete(E("Shipper"), RecordKey.Of(Guid.Parse(SpeedyExpress))).Status);
        Assert.Equal(DeleteStatus.Deleted, records.Delete(E("Shipper"), key).Status);
        Assert.Equal("missing", RowOf("Shipper", key));
        Assert.Equal(3, Scalar<int>("SELECT COUNT(*) FROM shippers"));
    }
    static long Id(object? reference) => ((RefValue)reference!).Id.AsInt64();

    string Detail(long order, long product) => records.Get(E("OrderDetail"), RecordKey.Of(order, product)) is { } r
        ? Dump(RecordJson.ToJson(E("OrderDetail"), r)) : "missing";

    /// <summary>"Composite key matches the primary key": the eight order details list in key order, one is read by its
    /// two-part key, a create names both key columns, a duplicate key is refused, an update changes the quantity but no
    /// key part, and a delete matches both columns and leaves every other line of the order and of the product alone.</summary>
    public void Order_details_are_listed_read_created_updated_and_deleted_by_their_composite_key()
    {
        var details = Page("OrderDetail");
        Assert.Equal(8, details.Total);
        // A reference sorts by its display text by default, then by the key columns: compare the keys as a set.
        Assert.Equal(["1,1", "1,2", "2,1", "2,3", "3,4", "3,5", "4,2", "4,6"],
            details.Items.Select(r => $"{Id(r["order"])},{Id(r["product"])}").Order(StringComparer.Ordinal));
        Assert.Equal("""{"product":{"id":1,"display":"Chai"},"quantity":3}""", Detail(2, 1));
        Assert.Equal("missing", Detail(9, 9));

        // Create: both key parts are given; the second line of the same order and product is a duplicate.
        Assert.True(records.Create(E("OrderDetail"), Json(new { order = 3, product = 1, quantity = 7 })).IsValid);
        Assert.Equal(9, Scalar<int>("SELECT COUNT(*) FROM order_details"));
        Assert.Equal(7, Scalar<int>("SELECT quantity FROM order_details WHERE order_id = 3 AND product_id = 1"));
        var again = records.Create(E("OrderDetail"), Json(new { order = 3, product = 1, quantity = 1 }));
        Assert.False(again.IsValid);
        Assert.Equal(9, Scalar<int>("SELECT COUNT(*) FROM order_details"));
        Assert.Equal(1, Page("OrderDetail", size: "100").Items.Count(r => Id(r["order"]) == 3 && Id(r["product"]) == 1));

        // Update: the quantity changes on that row only; a key part cannot change.
        var key = RecordKey.Of(3, 1);
        Assert.True(records.Update(E("OrderDetail"), key, Json(new { quantity = 8 })).IsValid);
        Assert.Equal(8, Scalar<int>("SELECT quantity FROM order_details WHERE order_id = 3 AND product_id = 1"));
        Assert.Equal(1, Scalar<int>("SELECT quantity FROM order_details WHERE order_id = 1 AND product_id = 2"));
        Assert.Equal(3, Scalar<int>("SELECT quantity FROM order_details WHERE order_id = 2 AND product_id = 1"));
        var moved = records.Update(E("OrderDetail"), key, Json(new { product = 2, quantity = 8 }));
        Assert.Equal(("product", "readOnly"), (Assert.Single(moved.Errors).Field, Assert.Single(moved.Errors).Code));

        // Delete: only the row with both columns matching goes (a soft delete on the removed_at mark).
        Assert.Equal(DeleteStatus.Deleted, records.Delete(E("OrderDetail"), key).Status);
        Assert.Equal("missing", Detail(3, 1));
        Assert.Equal(8, Page("OrderDetail").Total);
        Assert.Equal(1, Scalar<int>("SELECT COUNT(*) FROM order_details WHERE removed_at IS NOT NULL"));
        Assert.Equal(DeleteStatus.Missing, records.Delete(E("OrderDetail"), key).Status);
        Assert.NotEqual("missing", Detail(2, 1));
        Assert.NotEqual("missing", Detail(3, 4));
    }
}
