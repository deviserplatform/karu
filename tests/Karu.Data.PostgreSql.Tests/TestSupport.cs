using System.Data.Common;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>The helpers shared with the other provider test project forward to <c>Karu.Tests.TestSupport</c>.</summary>
internal static class TestSupport
{
    public static string RepoRoot() => Karu.Tests.TestSupport.RepoRoot();

    public static string GoldenDir => Path.Combine(RepoRoot(), "tests", "Karu.Data.PostgreSql.Tests", "golden");

    public static FieldDef Field(string name, FieldType type, bool required = true, bool unique = false,
        int precision = 12, int scale = 2, IReadOnlyList<string>? values = null) =>
        Karu.Tests.TestSupport.Field(name, type, required, unique, precision, scale, values);

    public static EntityDef Product() => Karu.Tests.TestSupport.Product();

    public static AppModel Catalogue() => Karu.Tests.TestSupport.Catalogue();

    public static void AssertGolden(string fileName, string actual) => Karu.Tests.TestSupport.AssertGolden(fileName, actual);

    public static void Exec(DbConnection c, string sql) => Karu.Tests.TestSupport.Exec(c, sql);

    public static object? Scalar(DbConnection c, string sql) => Karu.Tests.TestSupport.Scalar(c, sql);
}
