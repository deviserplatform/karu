using System.Data.Common;
using System.Text.RegularExpressions;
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
/// CHECK.</para></summary>
public sealed partial class SqlServerErrorMapper : IDbErrorMapper
{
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
        return entity.Key.Assigned && string.Equals(name, "pk_" + entity.Table, StringComparison.Ordinal) ? entity.Id.Name : null;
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
