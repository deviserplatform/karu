using System.Runtime.CompilerServices;

namespace Karu.Model.Tests;

static class TestPaths
{
    static string Here([CallerFilePath] string p = "") => Path.GetDirectoryName(p)!;
    public static string Fixtures => Path.Combine(Here(), "fixtures");
    public static string Schemas => Path.GetFullPath(Path.Combine(Here(), "..", "..", "schemas"));
}
