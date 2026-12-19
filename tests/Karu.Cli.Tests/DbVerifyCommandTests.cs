using System.Data.Common;
using Karu.Data.PostgreSql;
using Karu.Data.Sqlite;

namespace Karu.Cli.Tests;

/// <summary><c>karu db verify</c> (add-storage-mapping 11.4; mapped-schema-check "Verify command" and "Connection secrets
/// never printed"): runs through <see cref="Program.Run"/> on temp copies of <c>samples/legacy-orders</c> whose databases
/// are built from the sample's fixture scripts.</summary>
[Collection(CliCollection.Name)]
public sealed class DbVerifyCommandTests : IDisposable
{
    private const string Variable = "KARU_POSTGRES_CONNECTION";
    private const string SqlServerVariable = "KARU_CLI_VERIFY_SQLSERVER";

    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "karu-cli-dbverify-" + Guid.NewGuid().ToString("N"));
    private readonly string? _selection = Environment.GetEnvironmentVariable("KARU_DATASOURCE");
    private readonly string? _connection = Environment.GetEnvironmentVariable(Variable);
    private readonly string? _sqlServerConnection = Environment.GetEnvironmentVariable(SqlServerVariable);

    public DbVerifyCommandTests()
    {
        Directory.CreateDirectory(_tmp);
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", null);
        Environment.SetEnvironmentVariable(Variable, null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", _selection);
        Environment.SetEnvironmentVariable(Variable, _connection);
        Environment.SetEnvironmentVariable(SqlServerVariable, _sqlServerConnection);
        try { Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    internal static string SamplePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "samples", "legacy-orders");
    }

    private static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    /// <summary>A copy of the sample, without <c>data/</c>.</summary>
    private string CopySample()
    {
        var copy = Path.Combine(_tmp, "legacy-orders");
        CopyDir(SamplePath(), copy);
        if (Directory.Exists(Path.Combine(copy, "data"))) Directory.Delete(Path.Combine(copy, "data"), true);
        return copy;
    }

    private static string DatabaseOf(string root) => Path.Combine(root, "data", "legacy-orders.db");

    private static void Execute(Karu.Data.Dialect.IDialectProvider provider, string sql)
    {
        using var c = provider.Connections.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    /// <summary>The sample with its SQLite database built from <c>fixtures/sqlite.sql</c>.</summary>
    private string SampleWithDatabase()
    {
        var root = CopySample();
        Directory.CreateDirectory(Path.Combine(root, "data"));
        var provider = new SqliteProvider(DatabaseOf(root));
        Execute(provider, File.ReadAllText(Path.Combine(root, "fixtures", "sqlite.sql")));
        return root;
    }

    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Program.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    [Fact]
    public void Verify_the_sample()
    {
        var root = SampleWithDatabase();
        var r = Run("db", "verify", root);
        Assert.Equal(0, r.Code);
        Assert.EndsWith("mapped tables match the model\n", r.Out.Replace("\r\n", "\n"));
        Assert.DoesNotContain("error", r.Out);
        Assert.Equal("", r.Err);
    }

    [Fact]
    public void Verify_does_not_change_the_database()
    {
        var root = SampleWithDatabase();
        var before = File.ReadAllBytes(DatabaseOf(root));
        Assert.Equal(0, Run("db", "verify", root).Code);
        Assert.Equal(before, File.ReadAllBytes(DatabaseOf(root)));
    }

    [Fact]
    public void Verify_without_a_database_file_does_not_create_one()
    {
        var root = CopySample();
        var r = Run("db", "verify", root);
        Assert.Equal(1, r.Code);
        Assert.Contains("does not exist", r.Err);
        Assert.False(File.Exists(DatabaseOf(root)));
        Assert.False(Directory.Exists(Path.Combine(root, "data")));
    }

    [Fact]
    public void Verify_finds_an_error()
    {
        var root = SampleWithDatabase();
        // SQLite re-parses every view on DROP COLUMN and trips over the sample's join: take the view away meanwhile.
        var provider = new SqliteProvider(DatabaseOf(root));
        var view = File.ReadAllText(Path.Combine(root, "fixtures", "sqlite.sql"));
        view = view[view.IndexOf("CREATE VIEW product_sales", StringComparison.Ordinal)..];
        view = view[..(view.IndexOf(';', StringComparison.Ordinal) + 1)];
        Execute(provider, "DROP VIEW product_sales");
        Execute(provider, "ALTER TABLE Orders DROP COLUMN ShipCity");
        Execute(provider, view);
        var r = Run("db", "verify", root);
        Assert.Equal(1, r.Code);
        var line = Assert.Single(r.Out.Replace("\r\n", "\n").Split('\n'), l => l.StartsWith("error ", StringComparison.Ordinal));
        Assert.Contains("Orders", line);
        Assert.Contains("ShipCity", line);
        Assert.DoesNotContain("mapped tables match the model", r.Out);
    }

    [Fact]
    public void Verify_names_a_missing_table()
    {
        var root = SampleWithDatabase();
        Execute(new SqliteProvider(DatabaseOf(root)), "DROP TABLE order_items");
        var r = Run("db", "verify", root);
        Assert.Equal(1, r.Code);
        Assert.True(r.Out.Contains("error Sales.OrderItem order_items", StringComparison.Ordinal), r.Out);
    }

    [Fact]
    public void Verify_with_the_default_datasource_given_by_name()
    {
        var root = SampleWithDatabase();
        Assert.Equal(0, Run("db", "verify", root, "--datasource", "default").Code);
    }

    [Theory]
    [InlineData("db")]
    [InlineData("db", "verify")]
    [InlineData("db", "check", "x")]
    [InlineData("db", "verify", "x", "--datasource")]
    [InlineData("db", "verify", "x", "y")]
    public void Usage_error(params string[] args)
    {
        var r = Run(args);
        Assert.Equal(2, r.Code);
        Assert.Equal("", r.Out);
        Assert.Contains("Usage: karu <command>", r.Err);
        Assert.Contains("db verify <folder> [--datasource <name>]", r.Err);
    }

    [Fact]
    public void Model_errors_exit_1()
    {
        var root = CopySample();
        File.WriteAllText(Path.Combine(root, "app.yaml"), "not: [valid");
        var r = Run("db", "verify", root);
        Assert.Equal(1, r.Code);
    }

    [Fact]
    public void Unknown_datasource_exits_1()
    {
        var root = SampleWithDatabase();
        var r = Run("db", "verify", root, "--datasource", "nope");
        Assert.Equal(1, r.Code);
        Assert.Contains("'nope' is not declared", r.Err);
    }

    [Fact]
    public void Unreachable_server_prints_no_part_of_the_connection_string()
    {
        var root = SampleWithDatabase();
        Environment.SetEnvironmentVariable(Variable, "Host=127.0.0.1;Port=1;Username=verify_user_x;Password=pw-s3cret-x;Database=verify_db_x;Timeout=3");
        var r = Run("db", "verify", root, "--datasource", "postgres");
        Assert.Equal(1, r.Code);
        Assert.Contains("Data source 'postgres' cannot be reached", r.Err);
        foreach (var part in new[] { "127.0.0.1", "verify_user_x", "pw-s3cret-x", "verify_db_x", "Port=" })
        {
            Assert.DoesNotContain(part, r.Out);
            Assert.DoesNotContain(part, r.Err);
        }
    }

    [PostgresFact]
    public void Verify_a_postgresql_data_source()
    {
        var root = CopySample();
        using var schema = new PgSchema();
        using (var provider = new PostgreSqlProvider(schema.ConnectionString))
            Execute(provider, File.ReadAllText(Path.Combine(root, "fixtures", "postgresql.sql")));
        Environment.SetEnvironmentVariable(Variable, schema.ConnectionString);
        var r = Run("db", "verify", root, "--datasource", "postgres");
        Assert.True(r.Code == 0, r.Out + r.Err);
        Assert.Contains("mapped tables match the model", r.Out);
        Assert.DoesNotContain(schema.ConnectionString, r.Out + r.Err);
    }

    // ---- SQL Server (add-sqlserver-existing-databases 7.1) ----

    private static string PasswordOf(string connectionString) =>
        new DbConnectionStringBuilder { ConnectionString = connectionString }["Password"].ToString()!;

    private static void AssertNoSecret(string connectionString, string text)
    {
        Assert.DoesNotContain(connectionString, text);
        Assert.DoesNotContain(PasswordOf(connectionString), text);
    }

    /// <summary>A copy of the sample with a <c>sql</c> SQL Server data source reading <see cref="SqlServerVariable"/>, over a
    /// login that holds <c>fixtures/sqlserver.sql</c>.</summary>
    private string SqlServerCopy(SqlServerCliLogin login, bool storageForm)
    {
        var root = CopySample();
        if (storageForm) SqlServerCliSample.ApplyForm(root);
        SqlServerCliSample.AddSqlServer(root, "sql", SqlServerVariable);
        login.Load(File.ReadAllText(Path.Combine(root, "fixtures", "sqlserver.sql")));
        Environment.SetEnvironmentVariable(SqlServerVariable, login.ConnectionString);
        return root;
    }

    [Fact]
    public void The_sql_server_form_of_the_storage_file_is_the_sample_with_exactly_two_replacements()
    {
        var text = File.ReadAllText(Path.Combine(SamplePath(), "infra", "storage", "sales.yaml"));
        var form = SqlServerCliSample.Form(text);   // throws unless the sample holds 1 + 3 occurrences
        Assert.Contains("dialect: sqlserver", form);
        Assert.DoesNotContain("dialect: postgresql", form);
        Assert.DoesNotContain("type: timestamp", form);
        Assert.Equal(3, form.Split("type: datetime2").Length - 1);
        Assert.Equal(text.Length - ("postgresql".Length - "sqlserver".Length) + 3 * ("datetime2".Length - "timestamp".Length), form.Length);
    }

    [SqlServerCliFact]
    public void Verify_a_sqlserver_data_source()
    {
        using var login = new SqlServerCliLogin();
        var root = SqlServerCopy(login, storageForm: true);
        var r = Run("db", "verify", root, "--datasource", "sql");
        Assert.True(r.Code == 0, r.Out + r.Err);
        Assert.Contains("mapped tables match the model", r.Out);
        Assert.DoesNotContain(r.Out.Replace("\r\n", "\n").Split('\n'), l => l.StartsWith("error ", StringComparison.Ordinal));
        AssertNoSecret(login.ConnectionString, r.Out + r.Err);
    }

    [SqlServerCliFact]
    public void Verify_the_unchanged_sample_on_sqlserver_reports_the_three_date_time_errors()
    {
        using var login = new SqlServerCliLogin();
        var root = SqlServerCopy(login, storageForm: false);
        var r = Run("db", "verify", root, "--datasource", "sql");
        Assert.Equal(1, r.Code);
        var errors = r.Out.Replace("\r\n", "\n").Split('\n').Where(l => l.StartsWith("error ", StringComparison.Ordinal)).ToList();
        const string tail = " and has no time zone; the mapping must declare `type: datetime2` in a storage file with `dialect: sqlserver`";
        Assert.Equal(new[]
        {
            "error Sales.Order Orders.OrderDate: Sales.Order: OrderDate of Orders is datetime2(3)" + tail,
            "error Sales.Order Orders.CancelledAt: Sales.Order: CancelledAt of Orders is datetime2(3)" + tail,
            "error Sales.OrderDetail order_details.removed_at: Sales.OrderDetail: removed_at of order_details is datetime2(3)" + tail,
        }.Order(StringComparer.Ordinal), errors.Order(StringComparer.Ordinal));
        Assert.DoesNotContain("mapped tables match the model", r.Out);
        AssertNoSecret(login.ConnectionString, r.Out + r.Err);
    }
}
