using System.Reflection;
using Karu.DataAccess;

namespace Karu.DataAccess.Tests;

/// <summary>Q1: the IQueryCompiler seam hides SqlKata completely; an own translator fits behind it. Q8: runs on net10.0.</summary>
public class SeamTests
{
    [Fact]
    public void No_public_signature_of_the_data_access_assembly_mentions_SqlKata()
    {
        var asm = typeof(IQueryCompiler).Assembly;
        var leaks = new List<string>();
        foreach (var t in asm.GetExportedTypes())
        {
            if (Mentions(t)) leaks.Add(t.FullName!);
            if (t.BaseType is { } bt && Mentions(bt)) leaks.Add($"{t.Name} : {bt}");
            foreach (var i in t.GetInterfaces()) if (Mentions(i)) leaks.Add($"{t.Name} : {i}");
            foreach (var m in t.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                var types = m switch
                {
                    MethodInfo mi => mi.GetParameters().Select(p => p.ParameterType).Append(mi.ReturnType),
                    PropertyInfo pi => [pi.PropertyType],
                    FieldInfo fi => [fi.FieldType],
                    ConstructorInfo ci => ci.GetParameters().Select(p => p.ParameterType),
                    EventInfo ei => [ei.EventHandlerType!],
                    _ => [],
                };
                leaks.AddRange(types.Where(Mentions).Select(x => $"{t.Name}.{m.Name}: {x}"));
            }
        }
        Assert.Empty(leaks);
        // SqlKata is used, but only internally.
        Assert.Contains(asm.GetReferencedAssemblies(), a => a.Name == "SqlKata.Core");   // SqlKata's assembly name
        Assert.False(asm.GetTypes().Single(t => t.Name == "SqlKataQueryCompiler").IsPublic);
    }

    [Fact]
    public void Callers_cannot_even_compile_against_SqlKata()
    {
        // The library references SqlKata with PrivateAssets="compile": its DLL is deployed, its types are not
        // referenceable from this test project. This assembly therefore has no reference to SqlKata.
        Assert.DoesNotContain(typeof(SeamTests).Assembly.GetReferencedAssemblies(), a => a.Name == "SqlKata.Core");
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "SqlKata.Core.dll")));
    }

    private static bool Mentions(Type t) =>
        (t.Namespace?.StartsWith("SqlKata", StringComparison.Ordinal) ?? false) ||
        (t.IsGenericType && t.GetGenericArguments().Any(Mentions)) ||
        (t.HasElementType && Mentions(t.GetElementType()!));

    public static TheoryData<string> AllQueries => new(Db.Queries.Queries.Keys);

    [Theory]
    [MemberData(nameof(AllQueries))]
    public void Own_translator_behind_the_same_interface_returns_identical_results(string name)
    {
        using var conn = Db.Open();
        var def = Db.Q(name);
        var filters = name switch
        {
            "OrderReview" => new List<Compare> { new("note", "isNull", "false"), new("customer.name", "contains", "a") },
            "LinesWithCustomer" => [new("quantity", "ge", "1")],
            _ => [new Compare("status", "in", new List<object?> { "Submitted", "Draft" })],
        };
        var req = new QueryRequest(def, Db.User(), new Dictionary<string, object?> { ["minTotal"] = "50" },
            UserFilters: filters, Page: 1, PageSize: 3, IncludeTotal: true);
        var a = Db.Engine(QueryCompilers.SqlKataSqlite()).Execute(conn, req);
        var b = Db.Engine(QueryCompilers.HandWrittenSqlite()).Execute(conn, req);
        Assert.NotEmpty(a.Rows);
        Assert.Equal(a.Total, b.Total);
        Assert.Equal(a.Rows.Count, b.Rows.Count);
        for (var i = 0; i < a.Rows.Count; i++) Assert.Equal(a.Rows[i], b.Rows[i]);
    }

    [Fact]
    public void Runs_on_net10_with_the_pinned_packages()
    {
        Assert.Equal(10, Environment.Version.Major);
        var sqlKata = Assembly.Load("SqlKata.Core");
        Assert.Equal("4.0.1", sqlKata.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0]);
    }
}
