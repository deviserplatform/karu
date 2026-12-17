namespace Karu.Tools.Tests;

[Collection("tools")]
public sealed class RepositoryLicenceTests
{
    static readonly string[] ShippedIds = ["MIT", "Apache-2.0", "BSD-2-Clause", "BSD-3-Clause", "ISC", "0BSD", "PostgreSQL"];

    [NodeModulesFact]
    public void The_repository_passes_its_own_licence_check()
    {
        var result = ToolRunner.Run("licence-check", "--root", ToolRunner.Repository());
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Matches(@"^licence check passed: \d+ NuGet and \d+ npm packages$", result.Stdout.Trim().Split('\n').Last().Trim());
    }

    [Fact]
    public void Shipped_allow_list_has_exactly_the_seven_ids_and_a_reason_on_every_exception()
    {
        var lines = File.ReadAllLines(Path.Combine(ToolRunner.Repository(), "tools", "licences.allow.txt"))
            .Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToArray();
        var ids = lines.Where(l => !l.StartsWith("exception:")).ToArray();
        Assert.Equal(ShippedIds.Order(StringComparer.Ordinal), ids.Order(StringComparer.Ordinal));

        var exceptions = lines.Where(l => l.StartsWith("exception:")).Select(l => l["exception:".Length..].Split('|', 4).Select(p => p.Trim()).ToArray()).ToArray();
        Assert.Equal(12, exceptions.Length);
        Assert.All(exceptions, e =>
        {
            Assert.Equal(4, e.Length);
            Assert.Contains(e[0], new[] { "nuget", "npm" });
            Assert.All(e, field => Assert.NotEmpty(field));
        });
        Assert.Equal(
        [
            "nuget Microsoft.Data.SqlClient.SNI.runtime file:LICENSE.txt",
            "nuget Microsoft.NETCore.Platforms url:http://go.microsoft.com/fwlink/?LinkId=329770",
            "nuget NETStandard.Library url:https://github.com/dotnet/standard/blob/master/LICENSE.TXT",
            "nuget System.Buffers url:https://github.com/dotnet/corefx/blob/master/LICENSE.TXT",
            "nuget System.Memory url:https://github.com/dotnet/corefx/blob/master/LICENSE.TXT",
            "nuget System.Numerics.Vectors url:https://github.com/dotnet/corefx/blob/master/LICENSE.TXT",
            "nuget System.Threading.Tasks.Extensions url:https://github.com/dotnet/corefx/blob/master/LICENSE.TXT",
            "nuget xunit.abstractions url:https://raw.githubusercontent.com/xunit/xunit/master/license.txt",
            "npm lightningcss MPL-2.0",
            "npm lightningcss-linux-x64-gnu MPL-2.0",
            "npm caniuse-lite CC-BY-4.0",
            "npm lru-cache BlueOak-1.0.0",
        ], exceptions.Select(e => $"{e[0]} {e[1]} {e[2]}"));

        // add-sqlserver-provider D2: the SNI library is the one exception that names the SQL Server driver.
        Assert.Equal(["Microsoft.Data.SqlClient.SNI.runtime"], exceptions.Where(e => e[1].Contains("Microsoft.Data.SqlClient")).Select(e => e[1]));
        Assert.Equal("file:LICENSE.txt", exceptions.Single(e => e[1].Contains("Microsoft.Data.SqlClient"))[2]);
    }
}
