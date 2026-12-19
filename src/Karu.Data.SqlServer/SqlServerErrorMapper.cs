using System.Collections.Concurrent;
using System.Data.Common;
using System.Text.RegularExpressions;
using Dapper;
using Karu.Data.Dialect;
using Karu.Metamodel;
using Microsoft.Data.SqlClient;

namespace Karu.Data.SqlServer;

/// <summary>Maps a SQL Server unique violation (error 2601, a unique index; 2627, a primary key or unique constraint) on index
/// <c>ux_&lt;table&gt;_&lt;column&gt;</c> to the field that owns the column, a violation of <c>pk_&lt;table&gt;</c> to the <c>id</c> field of an
/// entity with an assigned key, and error 547 whose constraint kind is a foreign key to a foreign-key violation (design D8). A CHECK
/// violation (also 547) is not mapped. Only rows of the entity's own table count.
/// <para>The driver's 547 messages say "The INSERT statement conflicted with the FOREIGN KEY constraint ..." for a write of an unknown
/// reference and "The DELETE statement conflicted with the REFERENCE constraint ..." for a delete of a referenced row (each also with
/// "SAME TABLE" and "COLUMN" variants), so both kinds count. The messages are English; the number alone cannot tell a foreign key from a
/// CHECK.</para>
/// <para>A duplicate key of an entity with an assigned key on a constraint that is not <c>pk_&lt;table&gt;</c> (a legacy table whose
/// primary key SQL Server named, <c>PK__t__...</c>) is mapped to the <c>id</c> field when the catalog says that the constraint is the
/// primary key of the key column (add-sqlserver-existing-databases D8).</para></summary>
/// <param name="connections">Opens the connection of that catalog lookup, once per constraint, after the failed statement, on a
/// connection of its own. Null skips the lookup.</param>
public sealed partial class SqlServerErrorMapper(IConnectionFactory? connections = null) : IDbErrorMapper
{
    private readonly ConcurrentDictionary<(string? Schema, string Table, string Constraint, string Column), bool> _primaryKeys = new();

    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;
    private const int ConstraintConflict = 547;

    public string? TryMapUnique(DbException exception, EntityDef entity)
    {
        if (exception is not SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation } e) return null;
        var message = e.Message;
        if (ParseTable(message) is { } table && table != entity.Table) return null;
        if (ParseConstraint(message) is not { } name) return null;
        var prefix = $"ux_{entity.Table}_";
        if (name.StartsWith(prefix, StringComparison.Ordinal))
        {
            var column = name[prefix.Length..];
            return entity.Fields.FirstOrDefault(f => f.Column == column)?.Name;
        }
        if (!entity.Key.Assigned) return null;
        return string.Equals(name, "pk_" + entity.Table, StringComparison.Ordinal) || IsPrimaryKey(message, entity, name) ? entity.Id.Name : null;
    }

    /// <summary>Whether the catalog says that constraint <paramref name="name"/> on the table of the message is the primary key of the
    /// entity's key column.</summary>
    private bool IsPrimaryKey(string message, EntityDef entity, string name)
    {
        if (connections is null || entity.Key.Parts.Count != 1) return false;
        var qualified = ParseQualifiedTable(message);
        var schema = qualified?.Schema ?? (string.IsNullOrEmpty(entity.Schema) ? null : entity.Schema);
        return _primaryKeys.GetOrAdd((schema, entity.Table, name, entity.Id.Column), key => IsPrimaryKeyOf(key.Schema, key.Table, key.Constraint, key.Column));
    }

    private bool IsPrimaryKeyOf(string? schema, string table, string constraint, string column)
    {
        try
        {
            using var connection = connections!.Open();
            var columns = connection.Query<string>(
                "SELECT col.name FROM sys.key_constraints kc " +
                "JOIN sys.tables t ON t.object_id = kc.parent_object_id " +
                "JOIN sys.schemas s ON s.schema_id = t.schema_id " +
                "JOIN sys.index_columns ic ON ic.object_id = kc.parent_object_id AND ic.index_id = kc.unique_index_id " +
                "JOIN sys.columns col ON col.object_id = ic.object_id AND col.column_id = ic.column_id " +
                "WHERE kc.type = 'PK' AND kc.name = @constraint AND t.name = @table AND s.name = COALESCE(@schema, SCHEMA_NAME())",
                new { constraint, table, schema }).ToList();
            return columns.Count == 1 && string.Equals(columns[0], column, StringComparison.OrdinalIgnoreCase);
        }
        catch (DbException)
        {
            return false;
        }
    }

    /// <summary>The schema and table of "in object 'schema.table'"; the schema is null when the message names none.</summary>
    private static (string? Schema, string Table)? ParseQualifiedTable(string message)
    {
        var match = ObjectPattern().Match(message);
        if (!match.Success) return null;
        var qualified = match.Groups["name"].Value;
        var dot = qualified.LastIndexOf('.');
        return dot < 0 ? (null, qualified) : (qualified[..dot], qualified[(dot + 1)..]);
    }

    public bool TryMapForeignKey(DbException exception) =>
        exception is SqlException { Number: ConstraintConflict } e && IsForeignKeyConflict(e.Message);

    /// <summary>True when the 547 <paramref name="message"/> names a foreign key (<c>FOREIGN KEY</c>, <c>REFERENCE</c>, with their variants)
    /// and not a CHECK constraint.</summary>
    internal static bool IsForeignKeyConflict(string message)
    {
        var match = ConflictPattern().Match(message);
        if (!match.Success) return false;
        var kind = match.Groups["kind"].Value;
        return kind.Contains("FOREIGN KEY", StringComparison.Ordinal) || kind.Contains("REFERENCE", StringComparison.Ordinal);
    }

    /// <summary>The first quoted token after <c>constraint</c> or <c>index</c> in the driver's message: <c>'ux_t_sku'</c> in
    /// "...with unique index 'ux_t_sku'", <c>'pk_t'</c> in "Violation of PRIMARY KEY constraint 'pk_t'". Null when there is none.</summary>
    internal static string? ParseConstraint(string message)
    {
        var match = ConstraintPattern().Match(message);
        return match.Success ? match.Groups["name"].Value : null;
    }

    /// <summary>The table of "in object 'schema.table'" without its schema; null when the message names no object.</summary>
    internal static string? ParseTable(string message)
    {
        var match = ObjectPattern().Match(message);
        if (!match.Success) return null;
        var qualified = match.Groups["name"].Value;
        return qualified[(qualified.LastIndexOf('.') + 1)..];
    }

    [GeneratedRegex("""(?:constraint|index)\s+['"](?<name>[^'"]+)['"]""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ConstraintPattern();

    [GeneratedRegex("""conflicted with the (?<kind>[A-Z ]+?) constraint""", RegexOptions.CultureInvariant)]
    private static partial Regex ConflictPattern();

    [GeneratedRegex("""object\s+'(?<name>[^']+)'""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ObjectPattern();
}
