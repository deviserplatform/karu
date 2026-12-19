using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Karu.Tests;

/// <summary>
/// Turns the hand-written setup SQL of the shared tests, which is portable between SQLite and PostgreSQL, into SQL Server
/// SQL. The shared tests build their own tables with <c>TEXT</c> columns and insert explicit ids into the generated-id column
/// (<see cref="Dialect.IdColumn"/> is <c>IDENTITY</c> here); on SQL Server <c>text</c> cannot be compared, indexed or read in a
/// trigger, and an identity column refuses explicit values unless <c>IDENTITY_INSERT</c> is on. The tests expose no seam for
/// either (shared tests are not edited), so <see cref="TestDb.Open"/> returns a connection whose commands pass through
/// <see cref="Adapt"/>. Statements that need no change reach the server unchanged, and the provider's own SQL is never rewritten
/// (only connections opened by <see cref="TestDb"/> are wrapped).
/// </summary>
internal static partial class SharedSqlAdapter
{
    private const string Bin2 = "COLLATE Latin1_General_100_BIN2";

    // A column type follows the column name and a space: "name TEXT", never "(text TEXT" or "AS TEXT".
    [GeneratedRegex(@"(?<=[\w""\]]\s+)TEXT\s+(UNIQUE|PRIMARY\s+KEY)\b", RegexOptions.IgnoreCase)]
    private static partial Regex IndexedText();

    [GeneratedRegex(@"(?<=[\w""\]]\s+)TEXT\b(?!\s*\()", RegexOptions.IgnoreCase)]
    private static partial Regex PlainText();

    [GeneratedRegex(@"\bCOUNT\s*\(", RegexOptions.IgnoreCase)]
    private static partial Regex Count();

    // Concatenation is `||` in SQLite and PostgreSQL and `+` here; only the operator between two spaces counts.
    [GeneratedRegex(@"(?<=\S) \|\| (?=\S)")]
    private static partial Regex Concatenation();

    [GeneratedRegex(@"\bALTER\s+TABLE\s+(?<from>\w+)\s+RENAME\s+TO\s+(?<to>\w+)", RegexOptions.IgnoreCase)]
    private static partial Regex RenameTable();

    [GeneratedRegex(@"\bAS\s+Key\b", RegexOptions.IgnoreCase)]
    private static partial Regex KeyAlias();

    [GeneratedRegex(@"\bCREATE\s+TABLE\b", RegexOptions.IgnoreCase)]
    private static partial Regex CreateTable();

    [GeneratedRegex(@"\bAS\s+TEXT\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex CastToText();

    [GeneratedRegex(@"\bINSERT\s+INTO\s+(?<table>""?\w+""?)\s*\(\s*""?(?<column>id|\w+_id)""?\s*[,)]", RegexOptions.IgnoreCase)]
    private static partial Regex ExplicitIdInsert();

    /// <summary>The SQL Server form of <paramref name="sql"/>; <paramref name="hasIdentity"/> says whether a table has an identity column.</summary>
    public static string Adapt(string sql, Func<string, bool> hasIdentity) => Adapt(sql, (table, _) => hasIdentity(table));

    /// <summary>The SQL Server form of <paramref name="sql"/>; <paramref name="hasIdentity"/> says whether the table has an identity
    /// column and the first column of an explicit-id INSERT (named <c>id</c> or ending in <c>_id</c>) is it, or is named <c>id</c>.</summary>
    public static string Adapt(string sql, Func<string, string, bool> hasIdentity)
    {
        if (string.IsNullOrEmpty(sql)) return sql;
        var result = CastToText().Replace(sql, "AS nvarchar(max))");
        if (CreateTable().IsMatch(result))
        {
            result = IndexedText().Replace(result, m => $"nvarchar(450) {Bin2} {m.Groups[1].Value}");
            result = PlainText().Replace(result, $"nvarchar(max) {Bin2}");
        }
        result = Count().Replace(result, "COUNT_BIG(");
        result = Concatenation().Replace(result, " + ");
        result = RenameTable().Replace(result, "EXEC sp_rename '${from}', '${to}'");
        result = KeyAlias().Replace(result, "AS [Key]");
        return WrapIdentityInserts(result, hasIdentity);
    }

    private static string WrapIdentityInserts(string sql, Func<string, string, bool> hasIdentity)
    {
        var matches = ExplicitIdInsert().Matches(sql);
        if (matches.Count == 0) return sql;
        var createdWithIdentity = CreatedWithIdentity(sql);
        var builder = new System.Text.StringBuilder();
        var position = 0;
        foreach (Match match in matches)
        {
            var table = match.Groups["table"].Value.Trim('"');
            var column = match.Groups["column"].Value;
            if (!(column.Equals("id", StringComparison.OrdinalIgnoreCase) && createdWithIdentity.Contains(table)) && !hasIdentity(table, column)) continue;
            var end = sql.IndexOf(';', match.Index);
            end = end < 0 ? sql.Length : end;
            builder.Append(sql, position, match.Index - position)
                .Append($"SET IDENTITY_INSERT \"{table}\" ON; ")
                .Append(sql, match.Index, end - match.Index)
                .Append($"; SET IDENTITY_INSERT \"{table}\" OFF");
            position = end;
        }
        builder.Append(sql, position, sql.Length - position);
        return builder.ToString();
    }

    /// <summary>The tables a CREATE TABLE of this batch gives an identity column.</summary>
    private static HashSet<string> CreatedWithIdentity(string sql)
    {
        var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(sql, @"\bCREATE\s+TABLE\s+(?<table>""?\w+""?)\s*\((?<body>[^;]*)", RegexOptions.IgnoreCase))
            if (m.Groups["body"].Value.Contains("IDENTITY", StringComparison.OrdinalIgnoreCase))
                tables.Add(m.Groups["table"].Value.Trim('"'));
        return tables;
    }
}

/// <summary>A SQL Server connection whose commands run <see cref="SharedSqlAdapter.Adapt"/> on their text.</summary>
internal sealed class AdaptingConnection(DbConnection inner) : DbConnection
{
    public DbConnection Inner { get; } = inner;

    [AllowNull]
    public override string ConnectionString { get => Inner.ConnectionString; set => Inner.ConnectionString = value; }
    public override string Database => Inner.Database;
    public override string DataSource => Inner.DataSource;
    public override string ServerVersion => Inner.ServerVersion;
    public override ConnectionState State => Inner.State;
    public override void ChangeDatabase(string databaseName) => Inner.ChangeDatabase(databaseName);
    public override void Close() => Inner.Close();
    public override void Open() => Inner.Open();
    public override Task OpenAsync(CancellationToken cancellationToken) => Inner.OpenAsync(cancellationToken);
    /// <summary>The open transaction of this connection. SQL Server refuses a command without it on a connection with a pending
    /// transaction, where SQLite and PostgreSQL run it inside the transaction.</summary>
    internal AdaptingTransaction? Current { get; set; }

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
        Current = new AdaptingTransaction(this, Inner.BeginTransaction(isolationLevel));
    protected override DbCommand CreateDbCommand() => new AdaptingCommand(this, Inner.CreateCommand());

    protected override void Dispose(bool disposing)
    {
        if (disposing) Inner.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>True when the table has an identity column, asked on the same connection and transaction.</summary>
    internal bool HasIdentity(string table, string column, DbTransaction? transaction)
    {
        using var command = Inner.CreateCommand();
        command.Transaction = AdaptingTransaction.Unwrap(transaction);
        command.CommandText = "SELECT COUNT(*) FROM sys.identity_columns WHERE object_id = OBJECT_ID(@t) AND (name = @c OR @c = 'id')";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@t";
        parameter.Value = table;
        command.Parameters.Add(parameter);
        var columnParameter = command.CreateParameter();
        columnParameter.ParameterName = "@c";
        columnParameter.Value = column;
        command.Parameters.Add(columnParameter);
        return Convert.ToInt64(command.ExecuteScalar()) > 0;
    }
}

internal sealed class AdaptingCommand(AdaptingConnection connection, DbCommand inner) : DbCommand
{
    private AdaptingConnection? _connection = connection;
    private string _text = "";
    private DbTransaction? _transaction;

    [AllowNull]
    public override string CommandText { get => _text; set => _text = value ?? ""; }
    public override int CommandTimeout { get => inner.CommandTimeout; set => inner.CommandTimeout = value; }
    public override CommandType CommandType { get => inner.CommandType; set => inner.CommandType = value; }
    public override bool DesignTimeVisible { get => inner.DesignTimeVisible; set => inner.DesignTimeVisible = value; }
    public override UpdateRowSource UpdatedRowSource { get => inner.UpdatedRowSource; set => inner.UpdatedRowSource = value; }
    protected override DbConnection? DbConnection { get => _connection; set => _connection = (AdaptingConnection?)value; }
    protected override DbParameterCollection DbParameterCollection => inner.Parameters;
    protected override DbTransaction? DbTransaction
    {
        get => _transaction ?? _connection?.Current;
        set { _transaction = value; inner.Transaction = AdaptingTransaction.Unwrap(value); }
    }

    private DbCommand Prepared()
    {
        inner.Transaction = AdaptingTransaction.Unwrap(DbTransaction);
        inner.CommandText = inner.CommandType == CommandType.Text
            ? SharedSqlAdapter.Adapt(_text, (table, column) => _connection!.HasIdentity(table, column, DbTransaction))
            : _text;
        return inner;
    }

    public override void Cancel() => inner.Cancel();
    public override void Prepare() => Prepared().Prepare();
    public override int ExecuteNonQuery() => Prepared().ExecuteNonQuery();
    public override object? ExecuteScalar() => Prepared().ExecuteScalar();
    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => Prepared().ExecuteReader(behavior);
    public override Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken) => Prepared().ExecuteNonQueryAsync(cancellationToken);
    public override Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken) => Prepared().ExecuteScalarAsync(cancellationToken);
    protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken) =>
        await Prepared().ExecuteReaderAsync(behavior, cancellationToken);
    protected override DbParameter CreateDbParameter() => inner.CreateParameter();

    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>A transaction of an <see cref="AdaptingConnection"/>: it belongs to the wrapper, as library code checks.</summary>
internal sealed class AdaptingTransaction(AdaptingConnection connection, DbTransaction transaction) : DbTransaction
{
    private readonly DbTransaction _inner = transaction;

    protected override DbConnection DbConnection => connection;
    public override IsolationLevel IsolationLevel => _inner.IsolationLevel;
    public override void Commit() { Ended(); _inner.Commit(); }
    public override void Rollback() { Ended(); _inner.Rollback(); }

    private void Ended() { if (ReferenceEquals(connection.Current, this)) connection.Current = null; }

    /// <summary>The driver's transaction behind <paramref name="transaction"/>, which commands of the driver require.</summary>
    internal static DbTransaction? Unwrap(DbTransaction? transaction) => transaction is AdaptingTransaction a ? a._inner : transaction;

    protected override void Dispose(bool disposing)
    {
        if (disposing) { Ended(); _inner.Dispose(); }
        base.Dispose(disposing);
    }
}
