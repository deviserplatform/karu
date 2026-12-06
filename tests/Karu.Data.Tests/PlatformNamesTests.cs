using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.SqlKata;
using Xunit;

namespace Karu.Data.Tests;

public sealed class PlatformNamesTests
{
    public static TheoryData<PlatformTable> Tables()
    {
        var data = new TheoryData<PlatformTable>();
        foreach (var table in Enum.GetValues<PlatformTable>()) data.Add(table);
        return data;
    }

    [Theory, MemberData(nameof(Tables))]
    public void Name_Table_and_Quoted_without_a_schema(PlatformTable table)
    {
        var name = PlatformNames.Name(table);
        Assert.StartsWith("karu_", name);
        Assert.Null(PlatformNames.Default.Schema);
        Assert.Equal(name, PlatformNames.Default.Table(table));
        Assert.Equal($"\"{name}\"", PlatformNames.Default.Quoted(table));
    }

    [Theory, MemberData(nameof(Tables))]
    public void Table_and_Quoted_with_a_schema(PlatformTable table)
    {
        var names = new PlatformNames("karu");
        var name = PlatformNames.Name(table);
        Assert.Equal("karu", names.Schema);
        Assert.Equal($"karu.{name}", names.Table(table));
        Assert.Equal($"\"karu\".\"{name}\"", names.Quoted(table));
    }

    [Fact]
    public void Names_are_the_sixteen_distinct_tables_and_Quoted_covers_both_journals()
    {
        var all = Enum.GetValues<PlatformTable>().Select(PlatformNames.Name).ToArray();
        Assert.Equal(16, all.Length);
        Assert.Equal(16, all.Distinct().Count());
        Assert.Equal([.. all, "karu_migrations", "karu_platform_migrations"], PlatformNames.All);
        Assert.Equal("\"karu_migrations\"", PlatformNames.Default.Quoted(PlatformNames.Journal));
        Assert.Equal("\"karu_platform_migrations\"", PlatformNames.Default.Quoted(PlatformNames.PlatformJournal));
        Assert.Equal("\"k\".\"karu_migrations\"", new PlatformNames("k").Quoted(PlatformNames.Journal));
        Assert.Equal("\"k\".\"karu_platform_migrations\"", new PlatformNames("k").Quoted(PlatformNames.PlatformJournal));
        Assert.Throws<ArgumentException>(() => PlatformNames.Name((PlatformTable)999));
    }

    [Fact]
    public void Builder_insert_quotes_the_table_with_and_without_a_schema()
    {
        var insert = new PlatformInsert(PlatformTable.User, new Dictionary<string, object?> { ["subject"] = "dev:x" });
        Assert.Equal("INSERT INTO \"karu_user\" (\"subject\") VALUES (@p0) RETURNING id", PlatformSqlBuilder.Insert(insert).Sql);
        Assert.Equal("INSERT INTO \"k\".\"karu_user\" (\"subject\") VALUES (@p0) RETURNING id", PlatformSqlBuilder.Insert(insert, new PlatformNames("k")).Sql);
        Assert.Equal("UPDATE \"k\".\"karu_entity_type\" SET qualified_name = @name WHERE id = @id",
            PlatformSqlBuilder.RenameRegistry(PlatformTable.EntityType, 1, "A.B", new PlatformNames("k")).Sql);
        var k = new PlatformNames("k");
        Assert.Contains("INSERT INTO \"k\".\"karu_user\" ", PlatformSqlBuilder.UpsertUser("s", "d", null, 1, k).Sql);
        Assert.Equal("DELETE FROM \"k\".\"karu_user_role\" WHERE user_id = @userId", PlatformSqlBuilder.DeleteUserRoles(1, k).Sql);
        Assert.Equal("INSERT INTO \"k\".\"karu_user_role\" (user_id, role) VALUES (@userId, @role)", PlatformSqlBuilder.InsertUserRole(1, "r", k).Sql);
        Assert.Contains("INSERT INTO \"karu_user\" ", PlatformSqlBuilder.UpsertUser("s", "d", null, 1).Sql);
    }

    [Fact]
    public void Interface_defaults_use_the_names_of_the_implementation()
    {
        IPlatformSql sql = new FakePlatformSql(new PlatformNames("k"));
        Assert.Equal("\"k\".\"karu_user_role\"", sql.Names.Quoted(PlatformTable.UserRole));
        Assert.Contains("\"k\".\"karu_user_role\"", sql.InsertUserRole(1, "r").Sql);
        Assert.Contains("\"k\".\"karu_user_role\"", sql.DeleteUserRoles(1).Sql);
        Assert.Contains("\"k\".\"karu_user\"", sql.UpsertUser("s", "d", null, DateTime.UtcNow).Sql);
        Assert.Contains("\"k\".\"karu_entity_type\"", sql.RenameRegistry(PlatformTable.EntityType, 1, "A.B").Sql);
        Assert.Equal("\"karu_user_role\"", ((IPlatformSql)new FakePlatformSql(null)).InsertUserRole(1, "r").Sql.Split(' ')[2]);
    }

    private sealed class FakePlatformSql(PlatformNames? names) : IPlatformSql
    {
        public PlatformNames Names => names ?? PlatformNames.Default;
        public CompiledSql Insert(PlatformInsert insert) => PlatformSqlBuilder.Insert(insert, Names);
        public string GeneratedIdExpression => "";
        public string InitializationLock => "";
    }

    private static readonly string[] Joined = ["karu_approval_assignment", "karu_approval_step", "karu_approval_request", "karu_approval_definition", "karu_entity_type"];

    [Theory]
    [InlineData(KataDialect.PostgreSql, "\"karu\".\"")]
    [InlineData(KataDialect.Sqlite, "\"karu\".\"")]
    public void Pending_approval_query_qualifies_all_five_tables(KataDialect dialect, string prefix)
    {
        var query = new ApprovalPendingQuery(7, ["Approver"], [], 1, 20);
        var plain = new SqlKataQueryCompiler(dialect).Compile(query).Sql;
        var qualified = new SqlKataQueryCompiler(dialect, new PlatformNames("karu")).Compile(query).Sql;
        var viaPlatform = new PlatformQueryCompiler(dialect, new PlatformNames("karu")).Compile(query).Sql;
        Assert.Equal(qualified, viaPlatform);
        foreach (var table in Joined)
        {
            Assert.Contains($"\"{table}\"", plain);
            Assert.DoesNotContain($"\"karu\".\"{table}\"", plain);
            Assert.Contains($"{prefix}{table}\"", qualified);
            Assert.DoesNotContain($" \"{table}\"", qualified);
        }
        Assert.Equal(5, qualified.Split("\"karu\".\"karu_").Length - 1);
        Assert.Equal(plain.Replace("\"karu_", "\"karu\".\"karu_"), qualified);
    }

    [Fact]
    public void Generic_platform_queries_and_updates_qualify_the_table()
    {
        var names = new PlatformNames("karu");
        var compiler = new SqlKataQueryCompiler(KataDialect.PostgreSql, names);
        Assert.Contains("FROM \"karu\".\"karu_job_run\"", compiler.Compile(new PlatformQuery(PlatformTable.JobRun, [PlatformColumn.Id])).Sql);
        Assert.Contains("UPDATE \"karu\".\"karu_job_run\"", compiler.Compile(new PlatformUpdate(PlatformTable.JobRun,
            new Dictionary<PlatformColumn, object?> { [PlatformColumn.Status] = "Done" }, [(PlatformColumn.Id, 1L), (PlatformColumn.Status, "Running")])).Sql);
        Assert.Contains("FROM \"karu_job_run\"", new SqlKataQueryCompiler(KataDialect.PostgreSql).Compile(new PlatformQuery(PlatformTable.JobRun, [PlatformColumn.Id])).Sql);
    }
}
