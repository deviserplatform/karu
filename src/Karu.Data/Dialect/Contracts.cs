using System.Data.Common;
using Dapper;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Data.Platform;
using Karu.Extensions.Sdk;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.Dialect;

/// <summary>Opens a new connection for each unit of work; callers dispose it.</summary>
public interface IConnectionFactory
{
    DbConnection Open();
}

/// <summary>Platform-owned seam (ADR-0003): platform types in and out, no query-library type.</summary>
public interface IQueryCompiler
{
    CompiledQuery Compile(ResolvedQuery query);
    CompiledSql Compile(PlatformQuery query);
    CompiledSql Compile(PlatformUpdate update);
    CompiledSql Compile(ApprovalPendingQuery query) => throw new NotSupportedException("Approval pending queries are not supported by this compiler.");
}

/// <summary>Converts between field values and their storage form.</summary>
public interface IValueConverter
{
    object? ToDb(FieldDef field, object? value);
    object? FromDb(FieldDef field, object? stored);

    /// <summary>Converts a parsed query parameter to the dialect's binding form. Decimal thresholds are not stored
    /// fields and must not inherit a column's precision/scale restriction. The default retains standalone converters.</summary>
    object? ToQueryParameter(FieldDef field, object? value) => ToDb(field, value);

    /// <summary>The <see cref="System.Data.DbType"/> a parameter of <paramref name="type"/> is bound with, so a NULL
    /// stays typed (design D10). The default throws; the providers implement it.</summary>
    /// <exception cref="NotSupportedException">The type is not a parameter type (Enum, Value) or the converter does not implement it.</exception>
    System.Data.DbType ParameterType(FieldType type) => throw new NotSupportedException("This value converter has no parameter types.");

    /// <summary>The deletion time of <paramref name="entity"/>'s soft delete in storage form, for
    /// <see cref="IWriteBuilder.SoftDelete"/> (add-storage-mapping design D8): the platform <c>deletedAt</c> or a mapped
    /// timestamp column (a declared <c>timestamp</c> physical type binds UTC wall time); for a flag, the set flag. The
    /// default throws; the providers implement it.</summary>
    /// <exception cref="InvalidOperationException">The entity has no soft delete.</exception>
    object ToSoftDeleteDb(EntityDef entity, DateTime utcNow) => throw new NotSupportedException("This value converter has no soft-delete values.");
}

public interface ITypeMapper
{
    string ColumnType(FieldDef field);
}

public interface IDdlGenerator
{
    string Render(SchemaOperation operation);
}

public interface IWriteBuilder
{
    /// <summary>One INSERT statement returning the record's key (<c>RETURNING</c>); values are keyed by field name and already in
    /// storage form. A generated key (identity, database default, sequence) is left out of <paramref name="values"/> and read back; an
    /// assigned key (<see cref="KeyDef.Assigned"/>, add-record-keys D6) must be in <paramref name="values"/> under the id field's name and is
    /// written.</summary>
    /// <exception cref="ArgumentException">A generated key is among the values.</exception>
    /// <exception cref="NotSupportedException">An assigned key is missing from the values, or the provider cannot generate the key.</exception>
    CompiledSql Insert(EntityDef entity, IReadOnlyDictionary<string, object?> values);

    /// <summary>
    /// One UPDATE of the live record <paramref name="id"/> (a key of the entity's key type: the parameter is the raw integer, the
    /// uuid as the provider binds it, or the text): <c>SET</c> every given column, <c>WHERE "id" = @id AND
    /// "deleted_at" IS NULL</c>; values are keyed by field name and already in storage form. The affected row count is
    /// 0 when no live record has the id.
    /// </summary>
    /// <remarks>With a <paramref name="guard"/> (design D7), the WHERE clause ends with <c>AND "&lt;guard column&gt;"
    /// IN (@g0, @g1, ...)</c>, so a row whose state changed in the meantime is not written (0 rows affected). Without
    /// one the statement is exactly the unguarded UPDATE.</remarks>
    CompiledSql Update(EntityDef entity, RecordKey id, IReadOnlyDictionary<string, object?> values, UpdateGuard? guard = null);

    /// <summary>
    /// The soft delete of the live record <paramref name="id"/> (design D9): <c>UPDATE ... SET "deleted_at" = @p0
    /// WHERE "id" = @id AND "deleted_at" IS NULL</c>. <paramref name="deletedAtStored"/> is the deletion time already in
    /// storage form (<c>Values.ToDb(entity.DeletedAt, utcNow)</c>). The affected row count is 0 when no live record has
    /// the id.
    /// </summary>
    CompiledSql SoftDelete(EntityDef entity, RecordKey id, object deletedAtStored);

    /// <summary>
    /// The hard delete of the record <paramref name="id"/> (add-storage-mapping design D8): <c>DELETE FROM ... WHERE
    /// "id" = @id</c>, qualified with the entity's schema. It does not look at the live condition; the affected row
    /// count is 0 when no row has the id. The default throws; the providers implement it.
    /// </summary>
    CompiledSql HardDelete(EntityDef entity, RecordKey id) => throw new NotSupportedException("This write builder has no hard delete.");

    /// <summary>
    /// The existence check of an assigned key before its insert (add-record-keys D6): <c>SELECT 1 FROM ... WHERE "key" = @id</c>, qualified
    /// with the entity's schema and WITHOUT the live condition, so a soft-deleted row counts. It returns a row when the key is taken. The
    /// default throws; the providers implement it.
    /// </summary>
    CompiledSql KeyExists(EntityDef entity, RecordKey id) => throw new NotSupportedException("This write builder has no key existence check.");
}

/// <summary>
/// The optimistic guard of a guarded <see cref="IWriteBuilder.Update"/>: the row is written only while
/// <paramref name="Field"/> (a field name of the entity, typically its state field) holds one of
/// <paramref name="Values"/>, which are already in storage form. <paramref name="Values"/> must not be empty.
/// </summary>
public sealed record UpdateGuard(string Field, IReadOnlyList<object?> Values);

public interface IDbErrorMapper
{
    /// <summary>The field name whose unique index the exception violated, or null if it is not a unique violation.</summary>
    string? TryMapUnique(DbException exception, EntityDef entity);

    /// <summary>True when the exception is a foreign-key violation (SQLite extended code 787, PostgreSQL SQLSTATE 23503):
    /// a hard delete of a referenced row, or a write of an unknown reference. The default is false.</summary>
    bool TryMapForeignKey(DbException exception) => false;
}

/// <summary>SQL for the karu_migrations journal.</summary>
public interface IJournalSql
{
    string Create { get; }
    string SelectApplied { get; }
    string Insert { get; }
}

/// <summary>
/// SQL the migration runner runs around each script on the migration connection (design D10). A null member is
/// skipped.
/// </summary>
public interface IMigrationSessionSql
{
    /// <summary>Run before the script's transaction begins, outside it.</summary>
    string? BeforeScript { get; }

    /// <summary>A query run inside the transaction after the script, before commit; every row it returns is a broken
    /// reference, as <c>(table, rowid, parent, fkid)</c>.</summary>
    string? ForeignKeyCheck { get; }

    /// <summary>Run after the transaction committed or rolled back, also when the script failed.</summary>
    string? AfterScript { get; }

    /// <summary>The commands a script runs as, in order, all inside the script's one transaction (design D14 of
    /// add-sqlserver-provider). The default runs the script as one command. A provider may throw
    /// <see cref="MigrationScriptException"/> for text it refuses; the runner reports it as a failed script, before any
    /// command of that script ran.</summary>
    IReadOnlyList<string> Batches(string script) => [script];
}

/// <summary>A migration script the provider refuses to split into commands; <see cref="Line"/> is the 1-based line of the
/// offending text. The runner turns it into a script failure that names the script and the line.</summary>
public sealed class MigrationScriptException(int line, string reason) : Exception($"line {line}: {reason}")
{
    public int Line { get; } = line;
    public string Reason { get; } = reason;
}

/// <summary>Bundles the dialect parts. Selected by datasource dialect name.</summary>
public interface IDialectProvider
{
    string Name { get; }
    DialectLimits Limits { get; }
    IConnectionFactory Connections { get; }
    IQueryCompiler QueryCompiler { get; }
    IValueConverter Values { get; }
    ITypeMapper Types { get; }
    IDdlGenerator Ddl { get; }
    IWriteBuilder Writes { get; }
    IDbErrorMapper Errors { get; }
    IJournalSql Journal { get; }
    IMigrationSessionSql MigrationSession { get; }
    IPlatformMigrationProvider PlatformMigrations { get; }
    IPlatformSql PlatformSql { get; }

    /// <summary>Begins a root write transaction with the database-wide approval writer gate held. The default
    /// retains compatibility for standalone providers and consumers.</summary>
    DbTransaction BeginWriteTransaction(DbConnection connection, TimeSpan timeout) => connection.BeginTransaction();

    /// <summary>The number of rows the write <paramref name="statement"/> changed, run on <paramref name="connection"/> in
    /// <paramref name="transaction"/>. The default is the driver's own count; SQL Server reads <c>@@ROWCOUNT</c> instead,
    /// because a trigger without <c>SET NOCOUNT ON</c> hides the statement's count from the driver (add-sqlserver-existing-databases D7).</summary>
    int AffectedRows(DbConnection connection, CompiledSql statement, DbTransaction? transaction) =>
        connection.Execute(statement.Sql, RecordReader.Params(statement), transaction);

    /// <summary>A consistent read snapshot, without the approval writer gate. Standalone providers retain a
    /// safe serializable default; concrete providers may select an appropriate non-writing snapshot transaction.</summary>
    DbTransaction BeginReadTransaction(DbConnection connection) => connection.BeginTransaction(System.Data.IsolationLevel.Serializable);

    /// <summary>A session in which the database refuses every write and nothing persists (design D10): dispose it to
    /// roll back and close. The default throws; the providers implement it.</summary>
    /// <exception cref="NotSupportedException">The provider has no read-only session.</exception>
    ReadOnlySession OpenReadOnlySession() => throw new NotSupportedException("This provider has no read-only session.");

    /// <summary>
    /// The result column names of <paramref name="sql"/>, prepared inside <paramref name="session"/> without running it,
    /// or null when <see cref="System.Data.CommandBehavior.SchemaOnly"/> already does not run the statement (the default).
    /// SQLite overrides it because its driver steps the statement under SchemaOnly (add-sql-queries design D10 fallback).
    /// A statement the database cannot prepare throws the driver's <see cref="DbException"/>.
    /// </summary>
    IReadOnlyList<string>? PrepareResultColumns(ReadOnlySession session, string sql) => null;

    /// <summary>
    /// Design D10 (add-sqlserver-migrations): the problems of the login behind <see cref="OpenReadOnlySession"/> that would let a sql
    /// query write or read the wrong tables, checked at startup; empty when there is nothing to refuse. SQLite and PostgreSQL
    /// refuse writes in the session itself, so the default is empty.
    /// </summary>
    /// <param name="dataSourceName">Named in the message; null says <c>default</c>.</param>
    IReadOnlyList<string> CheckReadOnlySession(string? dataSourceName = null) => [];

    /// <summary>Reads the schema of a live database. The default throws; the providers implement it.</summary>
    /// <exception cref="NotSupportedException">The provider has no schema reader.</exception>
    ISchemaIntrospector Introspector => throw new NotSupportedException("This provider has no schema reader.");

    /// <summary>
    /// Design D5 (add-platform-schema): the refusal text when the platform schema is set but the connection's current schema
    /// already holds platform tables, and other checks a provider runs before writing; empty when there is nothing to refuse. The default (SQLite) is empty and opens no command.
    /// </summary>
    /// <param name="dataSourceName">Named in the message; null says <c>default</c>.</param>
    IReadOnlyList<string> CheckPlatformSchema(DbConnection connection, string? dataSourceName = null) => [];

    /// <summary>Idempotent; Dapper type handlers are process-wide, so call once at process start.</summary>
    void RegisterTypeHandlers();
}
