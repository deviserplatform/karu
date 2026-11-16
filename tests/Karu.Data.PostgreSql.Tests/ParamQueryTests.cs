using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>
/// add-sql-queries design D9/D16, PostgreSQL part: query parameters (<see cref="ListRequest.Params"/>) in named queries
/// on a code-built model: same model, data and expectations as the SQLite project's ParamQueryTests; each test runs
/// in a fresh schema.
/// </summary>
public class ParamQueryTests
{
    private static void Run(Action<ParamShop.Data> test)
    {
        using var schema = new PgSchema();
        using (var c = schema.Open())
            foreach (var e in ParamShop.Entities)
                TestSupport.Exec(c, string.Join("\n", SchemaOperation.ForNewEntity(e).Select(schema.Provider.Ddl.Render)));
        test(new ParamShop.Data(new RecordService(schema.Provider, ParamShop.Model), schema.Provider, schema.Open));
    }

    [PostgresFact] public void Parameter_narrows_the_list() => Run(ParamShop.Parameter_narrows_the_list);
    [PostgresFact] public void Decimal_boundary() => Run(ParamShop.Decimal_boundary);
    [PostgresFact] public void Wildcards_in_a_text_parameter() => Run(ParamShop.Wildcards_in_a_text_parameter);
    [PostgresFact] public void Date_boundary() => Run(ParamShop.Date_boundary);
    [PostgresFact] public void Datetime_boundary_with_an_offset() => Run(ParamShop.Datetime_boundary);
    [PostgresFact] public void Ref_parameter_eq_and_ne() => Run(ParamShop.Ref_parameter_eq_and_ne);
    [PostgresFact] public void Omitted_parameters_inside_any_and_not() => Run(ParamShop.Omitted_inside_any_and_not);
    [PostgresFact] public void Parameters_with_a_view_user_filters_and_a_row_filter() => Run(ParamShop.View_filters_and_row_filter);
    [PostgresFact] public void Parameter_value_is_bound_never_in_the_sql_text() => Run(ParamShop.Value_is_bound_not_in_sql);
    [PostgresFact] public void Decimal_parameter_precision_is_not_limited_by_the_compared_field() => Run(ParamShop.Decimal_parameter_precision);
    [PostgresFact] public void Int_parameter_is_an_Int64_threshold_not_a_stored_Int32() => Run(ParamShop.Int_parameter_is_an_Int64_threshold);
    [PostgresFact] public void Datetime_parameter_finer_than_a_millisecond_is_refused() => Run(ParamShop.Datetime_parameter_precision);
    [PostgresFact] public void Request_errors_come_before_parameter_value_errors() => Run(ParamShop.Error_split);
}

/// <summary>The fixture model, data and expectations of the parameter parity tests (copied in the other provider's
/// project; keep the two in step).</summary>
internal static class ParamShop
{
    internal sealed record Data(RecordService Service, IDialectProvider Provider, Func<DbConnection> Open);

    private static FieldDef F(string entity, string name, FieldType type, bool required = false, bool unique = false,
        IReadOnlyList<string>? values = null) =>
        new(name, type, Naming.Column(name), Label.ForField("pshop", entity, name), required: required, unique: unique,
            enumValues: values, precision: 12, scale: 2);

    private static FieldDef Ref(string entity, string name, string target) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("pshop", entity, name),
            target: new ReferenceTarget("Pshop." + target, Naming.Table("pshop", target)));

    public static readonly EntityDef Brand = new("pshop", "Brand", [F("Brand", "name", FieldType.String, required: true)]);
    public static readonly EntityDef Product = new("pshop", "Product",
    [
        F("Product", "sku", FieldType.String, required: true, unique: true),
        F("Product", "name", FieldType.String, required: true),
        Ref("Product", "brand", "Brand"),
        F("Product", "price", FieldType.Decimal),
        F("Product", "status", FieldType.Enum, required: true, values: ["Draft", "Active", "Discontinued"]),
        F("Product", "released", FieldType.Date),
        F("Product", "updated", FieldType.DateTime),
        F("Product", "stock", FieldType.Int),
    ]);

    public static EntityDef[] Entities => [Brand, Product];

    /// <summary>A parameter as MetamodelBuilder.BuildParams makes it: a synthetic field with the label
    /// <c>pshop.queries.&lt;Query&gt;.params.&lt;name&gt;</c>.</summary>
    private static QueryParamDef P(string query, string name, FieldType type, bool required = false, string? target = null)
    {
        var label = new Label($"pshop.queries.{query}.params.{name}", Naming.LabelText(name));
        var field = target is null
            ? new FieldDef(name, type, Naming.Column(name), label)
            : new FieldDef(name, FieldType.Ref, Naming.ReferenceColumn(name), label,
                target: new ReferenceTarget("Pshop." + target, Naming.Table("pshop", target)));
        return new QueryParamDef(name, field, required);
    }

    private static CondCompare Param(string path, CondOp op, string name) => new(path, op, new ParamRef(name));

    private static readonly string[] Select = ["sku", "name", "brand.name", "price", "status", "released", "updated"];

    private static QueryDef Q(string name, ConditionDef where, params QueryParamDef[] ps) =>
        new(name, "pshop", "Pshop.Product", Select, where, [new OrderDef("sku")]) { Params = ps };

    public static readonly QueryDef Cheap = Q("Cheap", Param("price", CondOp.Le, "maxPrice"), P("Cheap", "maxPrice", FieldType.Decimal));
    public static readonly QueryDef Named = Q("Named", Param("name", CondOp.Contains, "text"), P("Named", "text", FieldType.String));
    public static readonly QueryDef Since = Q("Since", Param("released", CondOp.Ge, "since"), P("Since", "since", FieldType.Date));
    public static readonly QueryDef After = Q("After", Param("updated", CondOp.Ge, "after"), P("After", "after", FieldType.DateTime));
    public static readonly QueryDef Stocked = Q("Stocked", Param("stock", CondOp.Ge, "min"), P("Stocked", "min", FieldType.Int));
    public static readonly QueryDef OfBrand = Q("OfBrand", Param("brand", CondOp.Eq, "brand"), P("OfBrand", "brand", FieldType.Ref, required: true, target: "Brand"));
    public static readonly QueryDef NotBrand = Q("NotBrand", Param("brand", CondOp.Ne, "brand"), P("NotBrand", "brand", FieldType.Ref, target: "Brand"));
    public static readonly QueryDef AnyOf = Q("AnyOf", new CondAny([new CondCompare("status", CondOp.Eq, "Active"), Param("price", CondOp.Le, "maxPrice")]),
        P("AnyOf", "maxPrice", FieldType.Decimal));
    public static readonly QueryDef NotOver = Q("NotOver", new CondNot(Param("price", CondOp.Gt, "maxPrice")), P("NotOver", "maxPrice", FieldType.Decimal));
    public static readonly QueryDef Plain = new("Plain", "pshop", "Pshop.Product", Select, null, [new OrderDef("sku")]);

    public static readonly AppModel Model = new("pshop", "Pshop",
        [new FeatureDef("pshop", "Pshop", [Brand, Product], [Cheap, Named, Since, After, Stocked, OfBrand, NotBrand, AnyOf, NotOver, Plain])],
        new DataSourceDef("default", "postgresql", null));

    private static long Create(Data d, EntityDef entity, object body)
    {
        var r = d.Service.Create(entity, JsonSerializer.SerializeToElement(body));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return (long)r.Record!["id"]!;
    }

    private static long NewBrand(Data d, string name) => Create(d, Brand, new { name });

    private static long NewProduct(Data d, string sku, string? price = null, string status = "Active", long? brand = null,
        string? name = null, string? released = null, string? updated = null, int? stock = null) =>
        Create(d, Product, new { sku, name = name ?? "Name " + sku, brand, price, status, released, updated, stock });

    private static Dictionary<string, IReadOnlyList<string>> P(params (string Name, string Value)[] values) =>
        values.ToDictionary(v => v.Name, v => (IReadOnlyList<string>)[v.Value]);

    private static (List<IDictionary<string, object?>> Rows, int Total, CompiledQuery Compiled) Execute(Data d, ResolvedQuery query)
    {
        var compiled = d.Provider.QueryCompiler.Compile(query);
        using var c = d.Open();
        var rows = c.Query(compiled.Data.Sql, new DynamicParameters(compiled.Data.Parameters))
            .Select(r => (IDictionary<string, object?>)r).ToList();
        var total = Convert.ToInt32(c.ExecuteScalar(compiled.Count.Sql, new DynamicParameters(compiled.Count.Parameters)), CultureInfo.InvariantCulture);
        return (rows, total, compiled);
    }

    private static ResolvedQuery Resolve(Data d, QueryDef query, ListRequest request, ConditionDef? rowFilter = null)
    {
        var r = QueryResolver.NamedQuery(Model, query, request, d.Provider.Values, rowFilter);
        Assert.True(r.IsValid, string.Join("; ", r.Errors.Select(e => $"{e.Parameter} {e.Code}: {e.Message}")));
        return r.Query!;
    }

    private static List<string> Skus(Data d, QueryDef query, params (string Name, string Value)[] ps) =>
        Skus(d, Execute(d, Resolve(d, query, new ListRequest { Params = P(ps) })));

    private static List<string> Skus(Data d, (List<IDictionary<string, object?>> Rows, int Total, CompiledQuery Compiled) r)
    {
        var sku = r.Compiled.Select.First(f => f.Path == "sku").Field;
        var skus = r.Rows.Select(row => (string)d.Provider.Values.FromDb(sku, r.Compiled.Values(row).First(v => v.Field.Path == "sku").Stored)!).ToList();
        Assert.Equal(skus.Count, r.Total);
        return skus;
    }

    /// <summary>named-queries "Parameter narrows the list" on a code-built model.</summary>
    public static void Parameter_narrows_the_list(Data d)
    {
        NewProduct(d, "A", "100.00");
        NewProduct(d, "B", "250.00");
        NewProduct(d, "C", "999.00");
        NewProduct(d, "N");
        Assert.Equal(["A", "B"], Skus(d, Cheap, ("maxPrice", "250")));
        Assert.Equal(["A"], Skus(d, Cheap, ("maxPrice", "249.99")));
        // Omitted (or empty): the comparison is left out, every live row is listed, as for a query without where.
        Assert.Equal(["A", "B", "C", "N"], Skus(d, Cheap));
        Assert.Equal(["A", "B", "C", "N"], Skus(d, Cheap, ("maxPrice", "")));
        Assert.Equal(Skus(d, Plain), Skus(d, Cheap));
    }

    /// <summary>named-queries "Decimal boundary": 10.49, 10.50 and 10.51 against 10.50.</summary>
    public static void Decimal_boundary(Data d)
    {
        NewProduct(d, "L", "10.49");
        NewProduct(d, "E", "10.50");
        NewProduct(d, "H", "10.51");
        Assert.Equal(["E", "L"], Skus(d, Cheap, ("maxPrice", "10.50")));
        Assert.Equal(["E", "L"], Skus(d, Cheap, ("maxPrice", "10.5")));
        Assert.Equal(["L"], Skus(d, Cheap, ("maxPrice", "10.49")));
    }

    /// <summary>named-queries "Wildcards in a text parameter".</summary>
    public static void Wildcards_in_a_text_parameter(Data d)
    {
        NewProduct(d, "P", name: "50% off");
        NewProduct(d, "Q", name: "500 off");
        NewProduct(d, "U", name: "a_b");
        NewProduct(d, "V", name: "axb");
        NewProduct(d, "W", name: @"c\d");
        NewProduct(d, "X", name: "cd");
        Assert.Equal(["P"], Skus(d, Named, ("text", "0%")));
        Assert.Equal(["U"], Skus(d, Named, ("text", "a_b")));
        Assert.Equal(["W"], Skus(d, Named, ("text", @"c\d")));
        Assert.Equal(["U"], Skus(d, Named, ("text", "A_B")));
    }

    public static void Date_boundary(Data d)
    {
        NewProduct(d, "D30", released: "2026-01-30");
        NewProduct(d, "D31", released: "2026-01-31");
        NewProduct(d, "F01", released: "2026-02-01");
        NewProduct(d, "NUL");
        Assert.Equal(["D31", "F01"], Skus(d, Since, ("since", "2026-01-31")));
        Assert.Equal(["F01"], Skus(d, Since, ("since", "2026-02-01")));
    }

    /// <summary>An offset is converted to UTC before comparing; the boundary instant is included.</summary>
    public static void Datetime_boundary(Data d)
    {
        NewProduct(d, "T0", updated: "2026-01-31T09:29:59Z");
        NewProduct(d, "T1", updated: "2026-01-31T09:30:00Z");
        NewProduct(d, "T2", updated: "2026-01-31T09:30:01Z");
        NewProduct(d, "NUL");
        Assert.Equal(["T1", "T2"], Skus(d, After, ("after", "2026-01-31T09:30:00Z")));
        Assert.Equal(["T1", "T2"], Skus(d, After, ("after", "2026-01-31T10:30:00+01:00")));
        Assert.Equal(["T2"], Skus(d, After, ("after", "2026-01-31T10:30:01+01:00")));
        Assert.Equal(["T0", "T1", "T2"], Skus(d, After, ("after", "2026-01-31T04:29:59-05:00")));
    }

    /// <summary>A ref parameter compares the foreign key with the id; ne never matches a row without a brand
    /// (ADR-0002: ne over NULL is not true).</summary>
    public static void Ref_parameter_eq_and_ne(Data d)
    {
        var lumina = NewBrand(d, "Lumina");
        var sonora = NewBrand(d, "Sonora");
        NewProduct(d, "L1", brand: lumina);
        NewProduct(d, "L2", brand: lumina);
        NewProduct(d, "S1", brand: sonora);
        NewProduct(d, "NB");
        var id = lumina.ToString(CultureInfo.InvariantCulture);
        Assert.Equal(["L1", "L2"], Skus(d, OfBrand, ("brand", id)));
        Assert.Equal(["S1"], Skus(d, NotBrand, ("brand", id)));
        Assert.Equal(["L1", "L2", "NB", "S1"], Skus(d, NotBrand));
    }

    /// <summary>named-queries "Inside any" and "Inside not".</summary>
    public static void Omitted_inside_any_and_not(Data d)
    {
        NewProduct(d, "A", "10.00", "Active");
        NewProduct(d, "B", "20.00", "Draft");
        NewProduct(d, "C", "900.00", "Draft");
        Assert.Equal(["A"], Skus(d, AnyOf));
        Assert.Equal(["A", "B"], Skus(d, AnyOf, ("maxPrice", "20")));
        Assert.Equal(["A", "B", "C"], Skus(d, NotOver));
        Assert.Equal(["A", "B"], Skus(d, NotOver, ("maxPrice", "20")));
    }

    /// <summary>Parameters with a view, user filters and a row filter: each only narrows, and the row filter is last.</summary>
    public static void View_filters_and_row_filter(Data d)
    {
        NewProduct(d, "PA", "10.00", "Active");
        NewProduct(d, "PB", "20.00", "Draft");
        NewProduct(d, "PC", "30.00", "Active");
        NewProduct(d, "XD", "40.00", "Active");
        NewProduct(d, "PE", "900.00", "Active");
        var view = new CondCompare("status", CondOp.Eq, "Active");
        var rowFilter = new CondCompare("status", CondOp.Ne, "Draft");
        var request = new ListRequest
        {
            Params = P(("maxPrice", "100")), View = view, Filters = ["sku:startsWith:p"], AllowedFilters = ["sku", "status"],
        };
        var query = Resolve(d, Cheap, request, rowFilter);
        Assert.Equal(["PA", "PC"], Skus(d, Execute(d, query)));

        var top = Assert.IsType<RAll>(query.Where);
        Assert.Equal(3, top.Items.Count);
        var live = Assert.IsType<RCompare>(top.Items[0]);
        Assert.Equal(Op.IsNull, live.Op);
        Assert.Equal(["price", "status", "sku"], Assert.IsType<RAll>(top.Items[1]).Items.Select(i => ((RCompare)i).Field.Path));
        var last = Assert.IsType<RCompare>(top.Items[2]);
        Assert.Equal(("status", Op.Ne), (last.Field.Path, last.Op)); // the row filter, still last

        // Omitting the parameter leaves the view, the filters and the row filter in force.
        var open = Resolve(d, Cheap, new ListRequest { View = view, Filters = ["sku:startsWith:p"], AllowedFilters = ["sku"] }, rowFilter);
        Assert.Equal(["PA", "PC", "PE"], Skus(d, Execute(d, open)));
        var hidden = Resolve(d, Cheap, new ListRequest { Params = P(("maxPrice", "100")), View = new CondCompare("status", CondOp.Eq, "Draft") }, rowFilter);
        Assert.Empty(Skus(d, Execute(d, hidden)));
    }

    /// <summary>The parameter value reaches only the bound parameters of the compiled query.</summary>
    public static void Value_is_bound_not_in_sql(Data d)
    {
        var price = Product.Field("price")!;
        var query = Resolve(d, Cheap, new ListRequest { Params = P(("maxPrice", "250.75")) });
        var compiled = d.Provider.QueryCompiler.Compile(query);
        Assert.Contains(d.Provider.Values.ToDb(price, 250.75m), compiled.Data.Parameters.Values);
        Assert.Contains(d.Provider.Values.ToDb(price, 250.75m), compiled.Count.Parameters.Values);
        Assert.DoesNotContain("250", compiled.Data.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain("250", compiled.Count.Sql, StringComparison.Ordinal);

        const string text = "zq9'; DROP TABLE x; --";
        var named = d.Provider.QueryCompiler.Compile(Resolve(d, Named, new ListRequest { Params = P(("text", text)) }));
        Assert.Contains(named.Data.Parameters.Values, v => v is string s && s.Contains("zq9", StringComparison.OrdinalIgnoreCase));
        foreach (var sql in new[] { named.Data.Sql, named.Count.Sql })
        {
            Assert.DoesNotContain("zq9", sql, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("DROP", sql, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Query thresholds are not stored values: keep their accepted precision without rounding.</summary>
    public static void Decimal_parameter_precision(Data d)
    {
        NewProduct(d, "LOW", "10.50");
        NewProduct(d, "HIGH", "10.51");
        var query = Resolve(d, Cheap, new ListRequest { Params = P(("maxPrice", "010.505")) });
        var result = Execute(d, query);
        Assert.Equal(["LOW"], Skus(d, result));
        object expected = d.Provider.Name == "sqlite" ? (object)10.505d : 10.505m;
        Assert.Contains(expected, result.Compiled.Data.Parameters.Values);
        Assert.Contains(expected, result.Compiled.Count.Parameters.Values);
        Assert.DoesNotContain("10.505", result.Compiled.Data.Sql, StringComparison.Ordinal);
        Assert.Throws<ValueConversionException>(() => d.Provider.Values.ToDb(Product.Field("price")!, 10.505m));
    }

    /// <summary>D9: an int threshold is any signed Int64; it is not narrowed to the stored Int32. ToDb (stored writes)
    /// still refuses values beyond Int32.</summary>
    public static void Int_parameter_is_an_Int64_threshold(Data d)
    {
        NewProduct(d, "LOW", stock: -5);
        NewProduct(d, "MID", stock: 7);
        NewProduct(d, "TOP", stock: int.MaxValue);
        NewProduct(d, "NUL");
        Assert.Equal(["MID", "TOP"], Skus(d, Stocked, ("min", "0")));
        Assert.Empty(Skus(d, Stocked, ("min", "2147483648")));
        Assert.Empty(Skus(d, Stocked, ("min", "3000000000")));
        Assert.Empty(Skus(d, Stocked, ("min", "9223372036854775807")));
        Assert.Equal(["LOW", "MID", "TOP"], Skus(d, Stocked, ("min", "-3000000000")));
        Assert.Equal(["LOW", "MID", "TOP"], Skus(d, Stocked, ("min", "-9223372036854775808")));
        var compiled = Execute(d, Resolve(d, Stocked, new ListRequest { Params = P(("min", "3000000000")) })).Compiled;
        Assert.Contains(3000000000L, compiled.Data.Parameters.Values);
        var stock = Product.Field("stock")!;
        if (d.Provider.Name != "sqlite") Assert.Throws<ValueConversionException>(() => d.Provider.Values.ToDb(stock, 3000000000L)); // stored ints stay Int32 on PostgreSQL
        Assert.Equal(3000000000L, d.Provider.Values.ToQueryParameter(stock, 3000000000L));
        Assert.Equal(7L, d.Provider.Values.ToQueryParameter(stock, 7L));
    }

    /// <summary>D9: a datetime threshold keeps no more than the stored millisecond; finer is refused, after converting an
    /// offset to UTC, and extra trailing zero digits are fine.</summary>
    public static void Datetime_parameter_precision(Data d)
    {
        NewProduct(d, "E", updated: "2026-03-01T00:00:00.000Z");
        NewProduct(d, "L", updated: "2026-03-01T00:00:00.001Z");
        foreach (var ok in new[] { "2026-03-01T00:00:00.0010000Z", "2026-03-01T01:00:00.0010000+01:00", "2026-02-28T19:00:00.001-05:00" })
            Assert.Equal(["L"], Skus(d, After, ("after", ok)));
        foreach (var bad in new[] { "2026-03-01T00:00:00.0005Z", "2026-03-01T00:00:00.0000001Z", "2026-03-01T01:00:00.0010001+01:00" })
        {
            var result = QueryResolver.NamedQuery(Model, After, new ListRequest { Params = P(("after", bad)) }, d.Provider.Values);
            var e = Assert.Single(result.Errors);
            Assert.Equal(("p.after", "paramInvalid", "After needs a date and time such as 2026-01-31T09:30:00Z."), (e.Parameter, e.Code, e.Message));
        }
    }

    /// <summary>D1.3: a response is all-400 (request shape) or all-422 (values).</summary>
    public static void Error_split(Data d)
    {
        var values = d.Provider.Values;
        var bad = QueryResolver.NamedQuery(Model, OfBrand, new ListRequest { Params = P(("brand", "x")) }, values);
        Assert.Equal([("p.brand", "paramInvalid")], bad.Errors.Select(e => (e.Parameter, e.Code)));
        var missing = QueryResolver.NamedQuery(Model, OfBrand, new ListRequest(), values);
        var e = Assert.Single(missing.Errors);
        Assert.Equal(("p.brand", "paramRequired", "Brand is required."), (e.Parameter, e.Code, e.Message));
        var mixed = QueryResolver.NamedQuery(Model, OfBrand, new ListRequest(Page: "0") { Params = P(("brand", "x")) }, values);
        Assert.Equal([("page", "invalid")], mixed.Errors.Select(e2 => (e2.Parameter, e2.Code)));
        var unknown = QueryResolver.NamedQuery(Model, OfBrand, new ListRequest { Params = P(("nope", "1")) }, values);
        Assert.Equal([("p.nope", "unknownParam")], unknown.Errors.Select(e2 => (e2.Parameter, e2.Code)));
    }
}
