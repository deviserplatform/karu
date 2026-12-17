using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using Karu.Data.Dialect;
using Karu.Data.Migrations;
using Karu.Data.Platform;
using Xunit;

namespace Karu.Data.Tests;

/// <summary>
/// add-sqlserver-provider D14, the shared seams: a provider that overrides nothing runs each script as one command and
/// the platform checksum covers the text before <c>Prepare</c>. The runners run against a recording fake connection, so
/// the tests need no database.
/// </summary>
public sealed class MigrationBatchSeamTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "karu-seam-" + Guid.NewGuid().ToString("N"));

    public MigrationBatchSeamTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private const string Journal = "CREATE JOURNAL";
    private const string Select = "SELECT APPLIED";
    private const string InsertJournal = "INSERT JOURNAL @version @name @checksum @appliedAt";
    private const string TwoBatches = "CREATE TABLE a (id int);\nGO\nCREATE VIEW v AS SELECT 1 AS x;\n";

    private string Script(string name, string text)
    {
        File.WriteAllText(Path.Combine(_dir, name), text);
        return name;
    }

    // --- application migrations ----------------------------------------------------------------------------------

    [Fact]
    public void A_provider_without_overrides_runs_a_script_as_one_command()
    {
        var db = new G6Db();
        Script("0001_create_a.sql", TwoBatches);
        var result = new MigrationRunner(new G6Provider(db, new G6DefaultSession())).Migrate(_dir);

        Assert.True(result.Succeeded, result.Failure?.Message);
        Assert.Equal(["0001_create_a.sql"], result.Applied);
        Assert.Equal([Journal, Select, TwoBatches, InsertJournal], db.Statements);
        Assert.Equal(["Commit"], db.Events.Where(e => e is "Commit" or "Rollback"));
        Assert.Equal(Checksum.Of(TwoBatches), db.Commands.Single(c => c.Sql == InsertJournal).Args["checksum"]);
    }

    [Fact]
    public void The_default_batches_are_the_script_itself()
    {
        IMigrationSessionSql session = new G6DefaultSession();
        Assert.Equal([TwoBatches], session.Batches(TwoBatches));
        Assert.Equal([""], session.Batches(""));
    }

    [Fact]
    public void Batches_run_in_order_inside_one_transaction_and_the_checksum_covers_the_full_text()
    {
        var db = new G6Db();
        Script("0001_create_a.sql", TwoBatches);
        var result = new MigrationRunner(new G6Provider(db, new G6SplitSession())).Migrate(_dir);

        Assert.True(result.Succeeded, result.Failure?.Message);
        Assert.Equal([Journal, Select, "CREATE TABLE a (id int);", "CREATE VIEW v AS SELECT 1 AS x;", InsertJournal], db.Statements);
        Assert.Equal(["Begin", "Commit"], db.Events.Where(e => e is "Begin" or "Commit" or "Rollback"));
        // Every command of the script, and the journal row, ran in the one transaction.
        Assert.All(db.Commands.Where(c => c.Sql != Journal && c.Sql != Select), c => Assert.True(c.InTransaction, c.Sql));
        Assert.Equal(Checksum.Of(TwoBatches), db.Commands.Single(c => c.Sql == InsertJournal).Args["checksum"]);
    }

    [Fact]
    public void A_failing_batch_rolls_back_before_the_failure_is_reported()
    {
        var db = new G6Db { FailOn = sql => sql.StartsWith("CREATE VIEW", StringComparison.Ordinal) };
        Script("0001_create_a.sql", TwoBatches);
        var result = new MigrationRunner(new G6Provider(db, new G6SplitSession())).Migrate(_dir);

        Assert.Empty(result.Applied);
        var failure = Assert.IsType<MigrationFailure>(result.Failure);
        Assert.Equal(MigrationFailureKind.ScriptFailed, failure.Kind);
        Assert.Equal("0001_create_a.sql", failure.Script);
        Assert.Equal("batch failed", failure.Message);
        Assert.DoesNotContain(InsertJournal, db.Statements);
        Assert.Equal(["Begin", "Rollback"], db.Events.Where(e => e is "Begin" or "Commit" or "Rollback"));
    }

    [Fact]
    public void A_refused_script_is_a_failure_naming_the_script_and_the_line_and_nothing_of_it_runs()
    {
        var db = new G6Db();
        Script("0001_ok.sql", "SELECT 1;");
        Script("0002_count.sql", "SELECT 1;\nGO 2\nSELECT 2;");
        var result = new MigrationRunner(new G6Provider(db, new G6RefusingSession())).Migrate(_dir);

        Assert.Equal(["0001_ok.sql"], result.Applied);
        var failure = Assert.IsType<MigrationFailure>(result.Failure);
        Assert.Equal(MigrationFailureKind.ScriptFailed, failure.Kind);
        Assert.Equal("0002_count.sql", failure.Script);
        Assert.Equal("Migration 0002_count.sql line 2: GO with a count is not supported.", failure.Message);
        Assert.DoesNotContain("SELECT 2;", db.Statements);
        Assert.Equal(1, db.Statements.Count(s => s == InsertJournal));
    }

    // --- platform migrations -------------------------------------------------------------------------------------

    private static string Sha(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static void Initialize(G6Db db, G6PlatformProvider provider) => new PlatformMigrationRunner(provider).Initialize();

    [Fact]
    public void A_platform_provider_without_overrides_runs_a_script_as_one_unprepared_command()
    {
        var db = new G6Db();
        var provider = new G6PlatformProvider(db, new PlatformScript(1, "one", TwoBatches));
        Initialize(db, provider);

        Assert.Equal([Journal, Select, TwoBatches, InsertJournal], db.Statements);
        Assert.Equal(Sha(TwoBatches), db.Commands.Single(c => c.Sql == InsertJournal).Args["checksum"]);
        Assert.Equal(TwoBatches, ((IPlatformMigrationProvider)new G6PlainPlatform()).Prepare(TwoBatches));
    }

    [Fact]
    public void The_platform_checksum_covers_the_text_before_prepare_and_batches_run_the_prepared_text()
    {
        var db = new G6Db();
        const string raw = "CREATE TABLE <schema>.a (id int);\nGO\nCREATE VIEW <schema>.v AS SELECT 1 AS x;";
        var provider = new G6PlatformProvider(db, new PlatformScript(1, "one", raw)) { Rewrite = s => s.Replace("<schema>", "s1") };
        new PlatformMigrationRunner(provider).Initialize();

        Assert.Equal([Journal, Select, "CREATE TABLE s1.a (id int);", "CREATE VIEW s1.v AS SELECT 1 AS x;", InsertJournal], db.Statements);
        Assert.Equal(Sha(raw), db.Commands.Single(c => c.Sql == InsertJournal).Args["checksum"]);
        Assert.Equal(["Begin", "Commit"], db.Events.Where(e => e is "Begin" or "Commit" or "Rollback"));
    }

    [Fact]
    public void A_failing_platform_batch_rolls_back_and_reports_the_script()
    {
        var db = new G6Db { FailOn = sql => sql.StartsWith("CREATE VIEW", StringComparison.Ordinal) };
        var provider = new G6PlatformProvider(db, new PlatformScript(1, "one", TwoBatches));
        provider.Split = true;
        var error = Assert.Throws<PlatformMigrationException>(() => new PlatformMigrationRunner(provider).Initialize());

        Assert.Equal("one", error.ScriptName);
        Assert.Equal("Platform migration 'one' failed.", error.Message);
        Assert.DoesNotContain(InsertJournal, db.Statements);
        Assert.Equal(["Begin", "Rollback"], db.Events.Where(e => e is "Begin" or "Commit" or "Rollback"));
    }

    [Fact]
    public void A_refused_platform_script_rolls_back_and_runs_nothing_of_it()
    {
        var db = new G6Db();
        var provider = new G6PlatformProvider(db, new PlatformScript(1, "one", "SELECT 1;\nGO 2\n")) { Refuse = true };
        var error = Assert.Throws<PlatformMigrationException>(() => new PlatformMigrationRunner(provider).Initialize());

        Assert.Equal("one", error.ScriptName);
        Assert.IsType<MigrationScriptException>(error.InnerException);
        Assert.Equal([Journal, Select], db.Statements);
        Assert.Equal(["Begin", "Rollback"], db.Events.Where(e => e is "Begin" or "Commit" or "Rollback"));
    }

    // --- fakes ---------------------------------------------------------------------------------------------------

    private sealed class G6DefaultSession : IMigrationSessionSql
    {
        public string? BeforeScript => null;
        public string? ForeignKeyCheck => null;
        public string? AfterScript => null;
    }

    private sealed class G6SplitSession : IMigrationSessionSql
    {
        public string? BeforeScript => null;
        public string? ForeignKeyCheck => null;
        public string? AfterScript => null;
        public IReadOnlyList<string> Batches(string script) => [.. script.Split("\nGO\n").Select(s => s.Trim()).Where(s => s.Length > 0)];
    }

    private sealed class G6RefusingSession : IMigrationSessionSql
    {
        public string? BeforeScript => null;
        public string? ForeignKeyCheck => null;
        public string? AfterScript => null;

        public IReadOnlyList<string> Batches(string script) =>
            script.Contains("GO 2") ? throw new MigrationScriptException(2, "GO with a count is not supported.") : [script];
    }

    private sealed class G6PlainPlatform : IPlatformMigrationProvider
    {
        public IReadOnlyList<PlatformScript> Scripts => [];
        public string CreateJournal => "";
        public string ReadJournal => "";
        public string InsertJournal => "";
        public DbConnection OpenConnection() => throw new NotSupportedException();
        public DbTransaction BeginInitialization(DbConnection connection) => throw new NotSupportedException();
    }

    private sealed class G6Db
    {
        public List<G6Command> Commands { get; } = [];
        public List<string> Events { get; } = [];
        public Func<string, bool>? FailOn { get; set; }
        public IEnumerable<string> Statements => Commands.Select(c => c.Sql);
    }

    private sealed record G6Command(string Sql, Dictionary<string, object?> Args, bool InTransaction);

    private sealed class G6PlatformProvider(G6Db db, params PlatformScript[] scripts) : IPlatformMigrationProvider, IMigrationSessionSql
    {
        public Func<string, string>? Rewrite { get; set; }
        public bool Split { get; set; }
        public bool Refuse { get; set; }

        public IReadOnlyList<PlatformScript> Scripts => scripts;
        public string CreateJournal => Journal;
        public string ReadJournal => Select;
        public string InsertJournal => MigrationBatchSeamTests.InsertJournal;
        public DbConnection OpenConnection() => new G6Connection(db);
        public DbTransaction BeginInitialization(DbConnection connection) => connection.BeginTransaction();

        // The runner only splits when the provider names a session; a provider with Rewrite or Split names itself.
        public IMigrationSessionSql? Session => Split || Refuse || Rewrite is not null ? this : null;

        string IPlatformMigrationProvider.Prepare(string sql) => Rewrite?.Invoke(sql) ?? sql;

        string? IMigrationSessionSql.BeforeScript => null;
        string? IMigrationSessionSql.ForeignKeyCheck => null;
        string? IMigrationSessionSql.AfterScript => null;

        IReadOnlyList<string> IMigrationSessionSql.Batches(string script) =>
            Refuse ? throw new MigrationScriptException(2, "GO with a count is not supported.")
                : [.. script.Split("\nGO\n").Select(s => s.Trim()).Where(s => s.Length > 0)];
    }

    private sealed class G6Provider(G6Db db, IMigrationSessionSql session) : IDialectProvider
    {
        public string Name => "fake";
        public DialectLimits Limits => new(1000, 18);
        public IConnectionFactory Connections { get; } = new G6Factory(db);
        public IQueryCompiler QueryCompiler => throw new NotSupportedException();
        public IValueConverter Values => throw new NotSupportedException();
        public ITypeMapper Types => throw new NotSupportedException();
        public IDdlGenerator Ddl => throw new NotSupportedException();
        public IWriteBuilder Writes => throw new NotSupportedException();
        public IDbErrorMapper Errors => throw new NotSupportedException();
        public IJournalSql Journal { get; } = new G6JournalSql();
        public IMigrationSessionSql MigrationSession => session;
        public IPlatformMigrationProvider PlatformMigrations => throw new NotSupportedException();
        public IPlatformSql PlatformSql => throw new NotSupportedException();
        public void RegisterTypeHandlers() { }
    }

    private sealed class G6JournalSql : IJournalSql
    {
        public string Create => MigrationBatchSeamTests.Journal;
        public string SelectApplied => Select;
        public string Insert => InsertJournal;
    }

    private sealed class G6Factory(G6Db db) : IConnectionFactory
    {
        public DbConnection Open() => new G6Connection(db);
    }

    private sealed class G6Connection(G6Db db) : DbConnection
    {
        public G6Db Db => db;

        [AllowNull] public override string ConnectionString { get; set; } = "";
        public override string Database => "fake";
        public override string DataSource => "fake";
        public override string ServerVersion => "0";
        public override ConnectionState State => ConnectionState.Open;
        public override void ChangeDatabase(string databaseName) { }
        public override void Close() { }
        public override void Open() { }
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
        {
            db.Events.Add("Begin");
            return new G6Transaction(this);
        }
        protected override DbCommand CreateDbCommand() => new G6DbCommand(this);
    }

    private sealed class G6Transaction(G6Connection connection) : DbTransaction
    {
        private bool _done;
        public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;
        protected override DbConnection DbConnection => connection;
        public override void Commit() { _done = true; connection.Db.Events.Add("Commit"); }
        public override void Rollback() { _done = true; connection.Db.Events.Add("Rollback"); }

        // Like a driver: disposing an uncommitted transaction rolls it back.
        protected override void Dispose(bool disposing)
        {
            if (disposing && !_done) Rollback();
            base.Dispose(disposing);
        }
    }

    private sealed class G6DbCommand(G6Connection connection) : DbCommand
    {
        private readonly G6Parameters _parameters = new();

        [AllowNull] public override string CommandText { get; set; } = "";
        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; }
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }
        protected override DbConnection? DbConnection { get => connection; set { } }
        protected override DbParameterCollection DbParameterCollection => _parameters;
        protected override DbTransaction? DbTransaction { get; set; }
        public override void Cancel() { }
        public override void Prepare() { }
        protected override DbParameter CreateDbParameter() => new G6Parameter();

        public override int ExecuteNonQuery()
        {
            Record();
            return 0;
        }

        public override object? ExecuteScalar()
        {
            Record();
            return null;
        }

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            Record();
            var table = new DataTable();
            foreach (var column in new[] { "version", "name", "checksum", "appliedat" })
                table.Columns.Add(column, column == "version" ? typeof(int) : typeof(string));
            return table.CreateDataReader();
        }

        private void Record()
        {
            var args = _parameters.Items.ToDictionary(p => p.ParameterName.TrimStart('@'), p => p.Value, StringComparer.OrdinalIgnoreCase);
            var sql = CommandText;
            connection.Db.Commands.Add(new(sql, args, DbTransaction is not null));
            if (connection.Db.FailOn?.Invoke(sql) == true) throw new G6DbException("batch failed");
        }
    }

    private sealed class G6DbException(string message) : DbException(message);

    private sealed class G6Parameter : DbParameter
    {
        public override DbType DbType { get; set; }
        public override ParameterDirection Direction { get; set; }
        public override bool IsNullable { get; set; }
        [AllowNull] public override string ParameterName { get; set; } = "";
        public override int Size { get; set; }
        [AllowNull] public override string SourceColumn { get; set; } = "";
        public override bool SourceColumnNullMapping { get; set; }
        public override object? Value { get; set; }
        public override void ResetDbType() { }
    }

    private sealed class G6Parameters : DbParameterCollection
    {
        public List<DbParameter> Items { get; } = [];
        public override int Count => Items.Count;
        public override object SyncRoot => Items;
        public override int Add(object value) { Items.Add((DbParameter)value); return Items.Count - 1; }
        public override void AddRange(Array values) { foreach (var v in values) Add(v!); }
        public override void Clear() => Items.Clear();
        public override bool Contains(object value) => Items.Contains((DbParameter)value);
        public override bool Contains(string value) => IndexOf(value) >= 0;
        public override void CopyTo(Array array, int index) => ((ICollection)Items).CopyTo(array, index);
        public override IEnumerator GetEnumerator() => Items.GetEnumerator();
        public override int IndexOf(object value) => Items.IndexOf((DbParameter)value);
        public override int IndexOf(string parameterName) => Items.FindIndex(p => p.ParameterName == parameterName);
        public override void Insert(int index, object value) => Items.Insert(index, (DbParameter)value);
        public override void Remove(object value) => Items.Remove((DbParameter)value);
        public override void RemoveAt(int index) => Items.RemoveAt(index);
        public override void RemoveAt(string parameterName) => Items.RemoveAt(IndexOf(parameterName));
        protected override DbParameter GetParameter(int index) => Items[index];
        protected override DbParameter GetParameter(string parameterName) => Items[IndexOf(parameterName)];
        protected override void SetParameter(int index, DbParameter value) => Items[index] = value;
        protected override void SetParameter(string parameterName, DbParameter value) => Items[IndexOf(parameterName)] = value;
    }
}
